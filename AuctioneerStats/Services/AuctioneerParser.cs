using AuctioneerStats.Data;
using AuctioneerStats.Models;
using Microsoft.Extensions.Logging;

namespace AuctioneerStats.Services;

/// <summary>
/// Pure C# streaming parser for Auc-ScanData.lua that extracts auction data
/// from nested Lua tuple arrays in the ropes format without external Lua dependencies.
/// </summary>
public class AuctioneerParser
{
    private readonly ILogger<AuctioneerParser>? _logger;

    public AuctioneerParser(ILogger<AuctioneerParser>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Parses the Lua file and extracts all auction records from faction ropes.
    /// </summary>
    /// <param name="luaContent">The full content of Auc-ScanData.lua</param>
    /// <param name="throwOnMalformed">Whether to throw on malformed tuples (default: true)</param>
    /// <returns>List of parsed auction records</returns>
    public List<ParsedAuctionRecord> Parse(string luaContent, bool throwOnMalformed = true)
    {
        var records = new List<ParsedAuctionRecord>();

        // Navigate: AucScanData -> scans -> [faction] -> ropes
        var factionRopesSection = ExtractFactionRopesSection(luaContent);
        if (factionRopesSection is null)
        {
            throw new InvalidDataException("Could not find faction ropes in Lua file");
        }

        // Each rope element is a string starting with "return {"
        var ropes = ExtractRopesArray(factionRopesSection);
        if (ropes is null)
        {
            throw new InvalidDataException("Could not extract ropes array");
        }

        // Process each rope sequentially
        foreach (var rope in ropes)
        {
            try
            {
                var record = ParseLuaTuple(rope);
                records.Add(record);
            }
            catch (InvalidDataException ex)
            {
                if (throwOnMalformed)
                {
                    throw;
                }

                _logger?.LogWarning(ex, "Skipping malformed record: {Message}", ex.Message);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Unexpected error parsing tuple");
            }
        }

        return records;
    }

    /// <summary>
    /// Unescapes Lua string escape sequences.
    /// </summary>
    /// <param name="input">The Lua string to unescape</param>
    /// <returns>Unescaped string</returns>
    private static string UnescapeLuaString(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        // Handle basic escape sequences
        var result = new System.Text.StringBuilder();
        int i = 0;

        while (i < input.Length)
        {
            char c = input[i];

            if (c == '\\' && i + 1 < input.Length)
            {
                char next = input[i + 1];
                switch (next)
                {
                    case '"':
                        result.Append('"');
                        i += 2;
                        break;
                    case '\\':
                        result.Append('\\');
                        i += 2;
                        break;
                    case 'n':
                        result.Append('\n');
                        i += 2;
                        break;
                    case 't':
                        result.Append('\t');
                        i += 2;
                        break;
                    case 'r':
                        result.Append('\r');
                        i += 2;
                        break;
                    case 'u':
                        // Handle \uXXXX Unicode escapes
                        if (i + 5 < input.Length)
                        {
                            string hex = input.Substring(i + 2, 4);
                            try
                            {
                                result.Append((char)Convert.ToInt32(hex, 16));
                                i += 6;
                            }
                            catch
                            {
                                result.Append(input, i, 6);
                                i += 6;
                            }
                        }
                        else
                        {
                            result.Append(input, i, 1);
                            i++;
                        }
                        break;
                    case 'Z':
                        // Lua's Zerospace - replace with space
                        result.Append(' ');
                        i += 2;
                        break;
                    default:
                        // Unknown escape, keep as-is
                        result.Append(c);
                        i++;
                        break;
                }
            }
            else
            {
                result.Append(c);
                i++;
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Parses a single Lua tuple into a ParsedAuctionRecord.
    /// Each rope is a string like: "return {" ... "}" containing nested tuples.
    /// </summary>
    private ParsedAuctionRecord ParseLuaTuple(string tupleString)
    {
        // Strip wrapper: each rope tuple string wraps as "return {" ... "}," — strip before parsing inner tuple
        string innerContent = tupleString;

        if (innerContent.StartsWith("return {"))
        {
            innerContent = innerContent.Substring(7); // remove "return {"
        }

        if (innerContent.EndsWith("}"))
        {
            innerContent = innerContent.TrimEnd(',').TrimEnd('}').Trim();
        }

        var record = new ParsedAuctionRecord();

        // Extract fields by Lua 1-based array indices (the structure is: return { index1, index2, ... })
        // We need to parse the nested tuple structure. The typical format is:
        // return { itemLink, nil, level, type, subType, price, minBid, seenAt, itemName, quantity, buyout, ... }

        // Extract and unescape each field
        record.ItemLink = ExtractStringAtIndex(innerContent, 1);
        record.ItemLevel = ExtractIntAtIndex(innerContent, 2);
        record.ItemType = ExtractStringAtIndex(innerContent, 3);
        record.ItemSubType = ExtractStringAtIndex(innerContent, 4);
        record.Price = ExtractLongAtIndex(innerContent, 6);
        record.FirstSeenTimestamp = ExtractLongAtIndex(innerContent, 8);
        record.ItemName = ExtractStringAtIndex(innerContent, 9);
        record.Quantity = ExtractIntAtIndex(innerContent, 11);
        record.MinBid = ExtractLongAtIndex(innerContent, 14);
        record.BuyoutPrice = ExtractLongAtIndex(innerContent, 16);
        record.SellerName = ExtractStringOrNilAtIndex(innerContent, 20);

        // Extract the original tuple string for debugging
        record.RawJsonTuple = tupleString;

        // Validate required fields
        if (string.IsNullOrEmpty(record.ItemLink))
            throw new InvalidDataException("Missing ItemLink");

        if (string.IsNullOrEmpty(record.ItemType))
            throw new InvalidDataException("Missing ItemType");

        if (string.IsNullOrEmpty(record.ItemSubType))
            throw new InvalidDataException("Missing ItemSubType");

        return record;
    }

    /// <summary>
    /// Extracts faction ropes section from the Lua content.
    /// </summary>
    private string? ExtractFactionRopesSection(string luaContent)
    {
        // Look for "ropes = {" pattern after faction names
        var ropesSectionMarker = "ropes";
        var startIndex = luaContent.IndexOf(ropesSectionMarker);

        if (startIndex == -1)
            return null;

        startIndex += ropesSectionMarker.Length;

        // Find the matching closing brace
        int braceCount = 0;
        int i = startIndex;

        while (i < luaContent.Length)
        {
            char c = luaContent[i];

            if (c == '{')
            {
                braceCount++;
            }
            else if (c == '}')
            {
                braceCount--;
            }

            if (braceCount == 0)
            {
                // Return everything from start to this closing brace
                return luaContent.Substring(startIndex, i - startIndex + 1);
            }

            i++;
        }

        return null;
    }

    /// <summary>
    /// Extracts ropes array (list of strings) from the faction section.
    /// </summary>
    private List<string>? ExtractRopesArray(string factionSection)
    {
        // Each rope is a string that starts with "return {"
        var ropes = new List<string>();

        var startIndex = 0;

        while (true)
        {
            int nextRopeIndex = factionSection.IndexOf("return {", startIndex);

            if (nextRopeIndex == -1)
                break;

            // Find the matching closing brace for this return statement
            int braceCount = 0;
            int i = nextRopeIndex;

            while (i < factionSection.Length)
            {
                char c = factionSection[i];

                if (c == '{')
                {
                    braceCount++;
                }
                else if (c == '}')
                {
                    braceCount--;
                }

                if (braceCount == 0)
                {
                    // Extract this rope string (including trailing comma)
                    var end = i + 1;

                    // Skip trailing whitespace and commas
                    while (end < factionSection.Length && (char.IsWhiteSpace(factionSection[end]) || factionSection[end] == ','))
                    {
                        end++;
                    }

                    var ropeString = factionSection.Substring(nextRopeIndex, end - nextRopeIndex);
                    ropes.Add(ropeString);

                    startIndex = end;
                    break;
                }

                i++;
            }
        }

        return ropes.Count > 0 ? ropes : null;
    }

    /// <summary>
    /// Extracts a string value at the given index from a tuple.
    /// Handles nil values by returning null.
    /// </summary>
    private string? ExtractStringAtIndex(string tuple, int index)
    {
        // Lua tuples are space/newline separated, need to find the right field
        // The structure is typically: return { val1, val2, val3, ... }

        // Find all quoted strings and their positions relative to indices
        var fields = ExtractFieldsFromTuple(tuple);

        if (index <= 0 || index > fields.Count)
            return null;

        // Unescape and return the field at the given index
        return UnescapeLuaString(fields[index - 1]);
    }

    /// <summary>
    /// Extracts all fields from a tuple, handling nested structures.
    /// </summary>
    private List<string> ExtractFieldsFromTuple(string tuple)
    {
        var fields = new List<string>();

        // Remove the "return {" wrapper and trailing "},"
        string content = tuple;

        if (content.StartsWith("return {"))
        {
            content = content.Substring(7); // remove "return {"
        }

        if (content.TrimEnd().EndsWith("}"))
        {
            content = content.TrimEnd('}', '}').Trim(',');
        }

        // Simple approach: split by comma, but handle nested structures
        var charStack = new Stack<int>();
        int lastFieldStart = 0;

        for (int i = 0; i < content.Length; i++)
        {
            char c = content[i];

            if (c == '{')
            {
                charStack.Push(i);
            }
            else if (c == '}' && charStack.Count > 0)
            {
                charStack.Pop();
            }
            else if (c == ',' && charStack.Count == 0)
            {
                // Found a field separator at top level
                var field = content.Substring(lastFieldStart, i - lastFieldStart).Trim();
                if (!string.IsNullOrEmpty(field))
                {
                    fields.Add(field);
                }

                lastFieldStart = i + 1;
            }
        }

        // Add the last field
        var lastField = content.Substring(lastFieldStart).Trim();
        if (!string.IsNullOrEmpty(lastField))
        {
            fields.Add(lastField);
        }

        return fields;
    }

    /// <summary>
    /// Extracts an integer at the given index from a tuple.
    /// </summary>
    private int ExtractIntAtIndex(string tuple, int index)
    {
        var fields = ExtractFieldsFromTuple(tuple);

        if (index <= 0 || index > fields.Count)
            throw new InvalidDataException($"Field at index {index} is missing or nil");

        string? field = UnescapeLuaString(fields[index - 1]);

        if (string.IsNullOrEmpty(field))
            return 0; // default for nil

        if (!int.TryParse(field.Trim(), out int value))
        {
            throw new InvalidDataException($"Invalid integer at index {index}: {field}");
        }

        return value;
    }

    /// <summary>
    /// Extracts a long (integer) at the given index from a tuple.
    /// </summary>
    private long ExtractLongAtIndex(string tuple, int index)
    {
        var fields = ExtractFieldsFromTuple(tuple);

        if (index <= 0 || index > fields.Count)
            return default(long); // default for nil

        string? field = UnescapeLuaString(fields[index - 1]);

        if (string.IsNullOrEmpty(field))
            return 0; // default for nil

        if (!long.TryParse(field.Trim(), out long value))
        {
            throw new InvalidDataException($"Invalid long at index {index}: {field}");
        }

        return value;
    }

    /// <summary>
    /// Extracts a string or null (for nil values) at the given index.
    /// </summary>
    private string? ExtractStringOrNilAtIndex(string tuple, int index)
    {
        var fields = ExtractFieldsFromTuple(tuple);

        if (index <= 0 || index > fields.Count)
            return null; // default for nil/missing

        string? field = UnescapeLuaString(fields[index - 1]);

        if (string.IsNullOrEmpty(field))
            return null; // nil value

        return field.Trim() == "nil" ? null : field;
    }
}
