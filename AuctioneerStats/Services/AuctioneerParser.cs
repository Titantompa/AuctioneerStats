using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AuctioneerStats.Models;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.Extensions.Logging;

namespace AuctioneerStats.Services;

/// <summary>
/// Streaming parser for Auctioneer AucScanData.lua files.
/// Parses the nested Lua tuple arrays in the ropes format without external Lua dependencies.
/// </summary>
public class AuctioneerParser
{
    private readonly ILogger<AuctioneerParser>? _logger;

    public AuctioneerParser(ILogger<AuctioneerParser>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Parses a Lua AucScanData structure into auction records.
    /// </summary>
    /// <param name="luaContent">The raw Lua content as string</param>
    /// <param name="throwOnMalformed">If true, throw InvalidDataException on malformed tuples; if false, skip malformed ones</param>
    /// <returns>List of parsed auction records</returns>
    public List<ParsedAuctionRecord> Parse(string luaContent, bool throwOnMalformed = true)
    {
        var records = new List<ParsedAuctionRecord>();

        // Find ALL ropes sections (can have multiple factions with rope data)
        var allRopesSections = FindAllRopesSections(luaContent);

        if (allRopesSections == null || allRopesSections.Count == 0)
        {
            _logger?.LogDebug("Could not find any ropes sections. Content preview: {Content}", luaContent.Length > 200 ? luaContent[..200] : luaContent);
            return records;
        }

        // Parse each rope tuple string from each faction's ropes section
        foreach (var ropesSection in allRopesSections)
        {
            var tuples = ExtractTupleStrings(ropesSection);

            foreach (var tupleString in tuples)
            {
                if (string.IsNullOrWhiteSpace(tupleString))
                    continue;

                try
                {
                    var record = ParseLuaTuple(tupleString, throwOnMalformed);
                    records.Add(record);
                }
                catch (InvalidDataException ex) when (!throwOnMalformed)
                {
                    _logger?.LogWarning(ex, "Skipping malformed tuple");
                }
            }
        }

        return records;
    }

    /// <summary>
    /// Finds all ropes sections in the Lua content.
    /// </summary>
    private List<string> FindAllRopesSections(string luaContent)
    {
        var ropesSections = new List<string>();

        // Find all occurrences of "ropes" key with single or double quotes
        int searchIndex = 0;
        while (true)
        {
            string pattern = "\"ropes\"";
            int pos = luaContent.IndexOf(pattern, searchIndex);

            if (pos == -1)
            {
                // Try single quotes as fallback
                pos = luaContent.IndexOf("'ropes'", searchIndex);
            }

            if (pos == -1)
                break;

            // Find the opening brace for this ropes section
            int braceStart = -1;
            for (int i = pos; i < luaContent.Length; i++)
            {
                if (luaContent[i] == '{')
                {
                    braceStart = i;
                    break;
                }
            }

            if (braceStart == -1)
            {
                searchIndex = pos + 1; // Continue from here
                continue;
            }

            // Find matching closing brace (handling nested braces in rope strings)
            int braceCount = 1;
            int braceIndex = braceStart + 1;
            while (braceIndex < luaContent.Length && braceCount > 0)
            {
                if (luaContent[braceIndex] == '{')
                    braceCount++;
                else if (luaContent[braceIndex] == '}')
                    braceCount--;

                braceIndex++;
            }

            // Return content from ropes opening to the matching closing brace
            var ropesSection = luaContent.Substring(braceStart, braceIndex - braceStart);
            
            // Only add if this section contains at least one rope tuple
            if (ropesSection.Contains("'return {"))
            {
                ropesSections.Add(ropesSection);
                searchIndex = pos + 1; // Continue searching after this one
            }
            else
            {
                searchIndex = braceStart + 1; // Continue from here
            }
        }

        return ropesSections;
    }

    /// <summary>
    /// Extracts tuple strings from a ropes array.
    /// Handles various rope array formats: 'return {{tuple}},' or just array of tuples
    /// </summary>
    private List<string> ExtractTupleStrings(string ropesSection)
    {
        var tuples = new List<string>();

        // Find all occurrences of 'return {{" followed by matching }}
        int searchIndex = 0;
        while (true)
        {
            // The rope format uses: 'return {{tuple},{tuple},...} - single quote, return, double braces, tuple content, double braces
            // Pattern: 'return {{ |cnIQ#:... or 'return {{|Hitem:... (pipe character right after {{)
            string pattern1 = "'return {";  // Tuple starting with single-quoted string content
            // Note: The Lua test data always uses single quotes for rope tuple strings, so we don't need pattern2

            int pos = ropesSection.IndexOf(pattern1, searchIndex);

            if (pos == -1)
            {
                // No more tuple strings found
                break;
            }

            // The opening sequence is 'return {{ followed by the tuple content
            // Format: 'return {{ |cnIQ#:...content...|h|r"}},"
            int tupleStart = pos + pattern1.Length;

            // Extract the tuple content - find the matching closing }} pairs
            string remaining = ropesSection.Substring(tupleStart);

            int braceDepth = 0;
            int endPos = -1;

            for (int j = 0; j < remaining.Length; j++)
            {
                char c = remaining[j];

                if (c == '{') braceDepth++;
                else if (c == '}') braceDepth--;

                // Tuple content is between {{ and }}. When braceDepth reaches -2, we found }}
                if (braceDepth == -1 && endPos == -1)
                {
                    endPos = j; // Position of second closing }
                    break;
                }
            }

            if (endPos >= 0)
            {
                // Split into individual scan entries
                
                string tupleContent = remaining.Substring(0, endPos + 1);

                Debug.Print($"Found tuple content: {tupleContent}");

                var tmp = tupleContent.Substring(1);
                
                while (true && tmp.Length > 0)
                {
                    // This finds the separator between scan instances
                    var separatorIndex = tmp.IndexOf("},{", StringComparison.InvariantCulture);

                    if (separatorIndex == -1)
                    {
                        // This is the end of a returned array
                        separatorIndex = tmp.IndexOf("},}", StringComparison.InvariantCulture);
                    }

                    if (separatorIndex == -1)
                    {
                        throw new InvalidDataException();
                    }
                    
                    var scanInstanceString = tmp.Substring(0, separatorIndex);
                    tmp = tmp.Substring(separatorIndex + 3);
                    
                    _logger?.LogDebug($"Extracted scan instance: {scanInstanceString}");
                 
                    tuples.Add(scanInstanceString);
                }

                searchIndex = tupleStart + endPos + 1; // Move past this tuple and its closing }}
            }
            else
            {
                searchIndex = pos + 1; // Continue searching from here
            }
        }

        return tuples;
    }

    // The item link doesn't really need to be extracted as it is the entire string.
    private string ExtractItemLinkFromField(string field)
    {
        // Strip wrapping quotes
        return field.Trim('\"');
    }
    
    /// <summary>
    /// Parses a single Lua tuple string into a ParsedAuctionRecord.
    /// </summary>
    private ParsedAuctionRecord ParseLuaTuple(string tupleString, bool throwOnMalformed = true)
    {
        // Clean up the tuple - remove outer quotes if present and the trailing },
        tupleString = tupleString.Trim();

        // The tuple looks like: |cnIQ1:|Hitem:253667::::::::10:1490:::::::::|h[Woolen Reagent Bag]|h|r",val,val,...,"seller",...
        // We need to extract all comma-separated fields respecting nested brackets/braces

        string[] fields = SplitTupleFields(tupleString);

        if (fields.Length < 20)
        {
            throw new InvalidDataException($"Expected at least 20 fields, got {fields.Length}. Tuple: {tupleString}");
        }

        // Extract fields based on Lua array indices (0-based in our string splitting)
        // Index 1 (array[0]) → ItemLink (extracted from field 0 which contains "|cnIQ#:|Hitem:XXXX...")
        if (string.IsNullOrEmpty(fields[0]))
        {
            throw new InvalidDataException("Missing itemLink field");
        }

        string itemLink = ExtractItemLinkFromField(fields[0]);

        // Index 2 (array[1]) → ItemLevel
        int itemLevel = ParseIntOrDefault(fields[1], 0);

        // Index 3 (array[2]) → ItemType
        int itemType = ParseIntOrDefault(fields[2], 0);

        // Index 4 (array[3]) → ItemSubType
        int subTypeId = ParseIntOrDefault(fields[3], 0);

        // Index 5 (array[4]) → unused (nil)

        // Index 6 (array[5]) → unused (nil)

        // Index 7 (array[6]) → unused (nil)

        // Index 8 (array[7]) → ScannedTimestamp
        long timestamp = ParseLongOrDefault(fields[7], 0);

        // Index 9 (array[8]) → ItemName
        string itemName = UnescapeLuaString(fields[8].Trim());

        // Index 10 (array[9]) → unused (nil)

        // Index 11 (array[10]) → Quantity
        int quantity = ParseIntOrDefault(fields[10], 0);

        // Index 12-14 → Various flags (be permissive about flag values)
        // Don't throw on unexpected flag values - just parse them or use defaults

        // Index 14 (array[14]) → unused (nil)
        
        // Index 15 (array[14]) → unused (nil)

        // Index 16 (array[14]) → unused (nil)
       
        // Index 17 (array[16]) → Buyoutprice
        long buyout = ParseLongOrDefault(fields[16], 0);

        // Index 18 (array[17]) → unused (nil)

        // Index 19 (array[18]) → unused (nil)

        // Index 20 (array[19]) → empty string or null/nil
        string? seller = string.IsNullOrEmpty(fields[19]) ? null : UnescapeLuaString(fields[19]);

        // Index 21 (array[20]) → unused (nil)

        // Index 22 (array[21]) → unused (nil)

        // Index 23 (array[22]) → ItemId
        int itemId = ParseIntOrDefault(fields[22], 0);

        return new ParsedAuctionRecord
        {
            ItemLink = itemLink,
            ItemLevel = itemLevel,
            ItemType = itemType,
            ItemSubType = subTypeId,
            ScannedTimestamp = timestamp,
            ItemName = itemName,
            Quantity = quantity,
            BuyoutPrice = buyout,
            SellerName = seller,
            ItemId = itemId,
            RawJsonTuple = tupleString // Store original for debugging
        };
    }

    /// <summary>
    /// Splits a Lua tuple string into fields by comma, respecting nested braces.
    /// </summary>
    private string[] SplitTupleFields(string tuple)
    {
        var fields = new List<string>();
        StringBuilder currentField = new();
        int braceCount = 0;
        int parenCount = 0;

        for (int i = 0; i < tuple.Length; i++)
        {
            char c = tuple[i];

            if (c == '{')
            {
                braceCount++;
                currentField.Append(c);
            }
            else if (c == '}')
            {
                braceCount--;
                currentField.Append(c);
            }
            else if (c == '(')
            {
                parenCount++;
                currentField.Append(c);
            }
            else if (c == ')')
            {
                parenCount--;
                currentField.Append(c);
            }
            else if (c == ',' && braceCount == 0 && parenCount == 0)
            {
                fields.Add(currentField.ToString());
                currentField.Clear();
            }
            else
            {
                currentField.Append(c);
            }
        }

        // Add the last field
        if (currentField.Length > 0)
        {
            fields.Add(currentField.ToString());
        }

        return fields.ToArray();
    }

    /// <summary>
    /// Extracts the cnIQ# prefix from a field to determine item class/type.
    /// </summary>
    private string ExtractCnIQField(string field)
    {
        const string CNIQ = "|cnIQ";

        int cnIndex = field.IndexOf(CNIQ, StringComparison.OrdinalIgnoreCase);
        if (cnIndex == -1)
        {
            return "Unknown";
        }

        // Extract the number after cnIQ#
        string prefixPart = field.Substring(cnIndex + CNIQ.Length).Trim();

        // The format is like "|cnIQ2:" so extract "2"
        int colonIndex = prefixPart.IndexOf(':');
        if (colonIndex > 0)
        {
            string numberStr = prefixPart[..colonIndex].Trim();
            if (int.TryParse(numberStr, out int cnValue))
            {
                // Map cnIQ values to readable types
                return $"cn{cnValue}";
            }
        }

        return "Unknown";
    }

    /// <summary>
    /// Unescapes Lua string escape sequences.
    /// Handles: \", \\, \n, \t, \r, \uXXXX (Unicode)
    /// </summary>
    private static string UnescapeLuaString(string value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        // Check if this is a quoted string that needs unescaping
        if (!value.StartsWith("'") && !value.StartsWith('"'))
            return value; // Not a string, or already a raw value

        // Strip the quotation marks
        value = value.Substring(1, value.Length - 2); 
        
        StringBuilder result = new();
        bool wasQuote = false;

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];

            if (!wasQuote)
            {
                // Outside quotes - keep as-is or handle raw escape outside string
                result.Append(c);
            }
            else if (c == '\\')
            {
                // Escape character - look ahead
                if (i + 1 < value.Length)
                {
                    char next = value[i + 1];

                    switch (next)
                    {
                        case '"': result.Append('"'); i++; break; // Escaped quote
                        case '\\': result.Append('\\'); i++; break; // Escaped backslash
                        case 'n': result.Append('\n'); i++; break; // Newline
                        case 't': result.Append('\t'); i++; break; // Tab
                        case 'r': result.Append('\r'); i++; break; // Carriage return
                        case 'u':
                            // Unicode escape \uXXXX
                            if (i + 5 < value.Length)
                            {
                                string hex = value.Substring(i + 2, 4);
                                try
                                {
                                    result.Append((char)Convert.ToInt32(hex, 16));
                                    i += 4; // Skip past \uXXXX
                                }
                                catch
                                {
                                    result.Append(next);
                                }
                            }
                            else
                            {
                                result.Append(next);
                            }
                            break;
                        case '\0':
                            // Null character (end of string in some Lua versions)
                            result.Append('\u0000');
                            i++;
                            break;
                        default:
                            // Unknown escape - keep the backslash and next char
                            result.Append(next);
                            i++;
                            break;
                    }

                    wasQuote = true;
                }
            }
            else if (c == '"' || c == '\'')
            {
                // End of string
                wasQuote = false;
            }
            else
            {
                result.Append(c);
            }
        }
        
        return result.ToString();
    }

    /// <summary>
    /// Parses an integer field, or returns default if not valid.
    /// </summary>
    private static int ParseIntOrDefault(string value, int defaultValue)
    {
        if (string.IsNullOrEmpty(value) || value.Equals("nil", StringComparison.OrdinalIgnoreCase))
            return defaultValue;

        try
        {
            return int.Parse(value.Trim());
        }
        catch
        {
            return defaultValue;
        }
    }

    /// <summary>
    /// Parses a long field, or returns default if not valid.
    /// </summary>
    private static long ParseLongOrDefault(string value, long defaultValue)
    {
        if (string.IsNullOrEmpty(value) || value.Equals("nil", StringComparison.OrdinalIgnoreCase))
            return defaultValue;

        try
        {
            return long.Parse(value.Trim());
        }
        catch
        {
            return defaultValue;
        }
    }
}
