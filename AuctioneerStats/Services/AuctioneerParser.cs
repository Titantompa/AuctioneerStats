using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AuctioneerStats.Models;

namespace AuctioneerStats.Services;

public interface IAuctioneerParser
{
    Task<ParsedScan> ParseAsync(
        Stream stream,
        CancellationToken cancellationToken = default);

    ParsedScan Parse(
        string lua,
        bool throwOnMalformed = true,
        CancellationToken cancellationToken = default);
}

public sealed class AuctioneerParser(ILogger<AuctioneerParser> logger) : IAuctioneerParser
{
    private const decimal SupportedFileVersion = 1.4m;
    private const int FieldCount = 27;
    private const string QuotedString = """(?:"(?>[^"\\]+|\\[\s\S])*"|'(?>[^'\\]+|\\[\s\S])*')""";
    private const string LineOrBlockComment = """--(?:\[(?<commentLevel>=*)\[[\s\S]*?\]\k<commentLevel>\]|[^\r\n]*)""";
    private const string Number = @"[+-]?(?:0[xX][0-9a-fA-F]+|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)";

    // Match a nested table while keeping braces inside strings and comments opaque.
    private const string Table = """\{(?>(?:""" + QuotedString + "|" + LineOrBlockComment
        + """|(?<depth>\{)|(?<-depth>\})|[^{}"'-]+|-(?!-))*)(?(depth)(?!))\}""";

    private static readonly Regex Trivia = new(@"\G(?:\s+|" + LineOrBlockComment + ")*", RegexOptions.Compiled);
    private static readonly Regex Assignment = new(@"\GAucScanData\s*=", RegexOptions.Compiled);
    private static readonly Regex Return = new(@"\Greturn\b", RegexOptions.Compiled);
    private static readonly Regex FieldName = new(@"\G(?:\[\s*(?<key>" + QuotedString
        + @")\s*\]|(?<name>[a-zA-Z_][a-zA-Z_0-9]*))\s*=", RegexOptions.Compiled);
    private static readonly Regex Value = new(@"\G(?:" + QuotedString + "|" + Table
        + @"|(?:nil|true|false)\b|" + Number + ")", RegexOptions.Compiled);
    private static readonly Regex ItemIdPattern = new(@"item:([0-9]+)\b", RegexOptions.Compiled);
    private static readonly Regex Escape = new(
        @"\\(?:(?:x[0-9a-fA-F]{2}|[0-9]{1,3})(?:\\(?:x[0-9a-fA-F]{2}|[0-9]{1,3}))*|z\s*|u\{[0-9a-fA-F]+\}|u[0-9a-fA-F]{4}|\r\n|[\s\S]|$)",
        RegexOptions.Compiled);
    private static readonly Regex ByteEscape = new(@"\\(x[0-9a-fA-F]{2}|[0-9]{1,3})", RegexOptions.Compiled);
    private static readonly Encoding Utf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);

    public async Task<ParsedScan> ParseAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        var lua = await reader.ReadToEndAsync(cancellationToken);
        return Parse(lua, cancellationToken: cancellationToken);
    }

    public ParsedScan Parse(
        string lua,
        bool throwOnMalformed = true,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = SkipTrivia(lua, lua.StartsWith('\uFEFF') ? 1 : 0);
        var assignment = Assignment.Match(lua, start);
        if (!assignment.Success)
        {
            throw new InvalidDataException("The file must start with an AucScanData assignment.");
        }

        var (fileVersion, scans) = ReadScanHeader(lua, assignment.Index + assignment.Length);
        var records = new List<ParsedAuctionRecord>();
        var coveredFactions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var faction in ReadTable(lua, scans.Index))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var factionName = faction.Name
                ?? throw new InvalidDataException("Expected a faction name in the scans table.");
            var ropes = ReadRequiredTable(lua, faction.Value.Index, "ropes");
            coveredFactions.Add(factionName);
            var ropeNumber = 0;
            foreach (var rope in ReadTable(lua, ropes.Index))
            {
                cancellationToken.ThrowIfCancellationRequested();
                ropeNumber++;
                try
                {
                    if (rope.Name is not null)
                    {
                        throw new InvalidDataException("Expected an array of rope strings.");
                    }

                    var text = ReadString(rope.Value, "rope");
                    ReadRope(text, factionName, ropeNumber, records, throwOnMalformed, cancellationToken);
                }
                catch (InvalidDataException exception) when (!throwOnMalformed)
                {
                    logger.LogWarning(exception, "Skipping malformed rope {RopeNumber} for {Faction}.",
                        ropeNumber, factionName);
                }
                catch (InvalidDataException exception)
                {
                    throw new InvalidDataException($"Invalid rope {ropeNumber} for {factionName}. {exception.Message}",
                        exception);
                }
            }
        }

        return new ParsedScan(fileVersion, records) { CoveredFactions = coveredFactions };
    }

    private static (string FileVersion, Match Scans) ReadScanHeader(string text, int start)
    {
        string? fileVersion = null;
        Match? scans = null;
        foreach (var field in ReadTable(text, start))
        {
            switch (field.Name)
            {
                case "Version":
                    if (fileVersion is not null || !decimal.TryParse(field.Value.ValueSpan, NumberStyles.Float,
                            CultureInfo.InvariantCulture, out var version))
                    {
                        throw new InvalidDataException("Expected a single numeric Version field.");
                    }

                    fileVersion = field.Value.Value;
                    if (version != SupportedFileVersion)
                    {
                        throw new UnsupportedScanVersionException(fileVersion);
                    }

                    break;
                case "scans":
                    if (scans is not null || text[field.Value.Index] != '{')
                    {
                        throw new InvalidDataException("Expected a single scans table.");
                    }

                    scans = field.Value;
                    break;
            }
        }

        return (fileVersion ?? throw new InvalidDataException("Missing Version field."),
            scans ?? throw new InvalidDataException("Missing scans table."));
    }

    private void ReadRope(
        string text,
        string factionName,
        int ropeNumber,
        List<ParsedAuctionRecord> records,
        bool throwOnMalformed,
        CancellationToken cancellationToken)
    {
        var prefix = Return.Match(text, SkipTrivia(text, 0));
        if (!prefix.Success)
        {
            throw new InvalidDataException("A rope must start with return.");
        }

        var tableStart = SkipTrivia(text, prefix.Index + prefix.Length);
        var table = Value.Match(text, tableStart);
        if (!table.Success || text[tableStart] != '{' || SkipTrivia(text, tableStart + table.Length) != text.Length)
        {
            throw new InvalidDataException("A rope must return a single complete tuple array.");
        }

        var tupleNumber = 0;
        foreach (var tuple in ReadTable(text, tableStart))
        {
            cancellationToken.ThrowIfCancellationRequested();
            tupleNumber++;
            try
            {
                if (tuple.Name is not null)
                {
                    throw new InvalidDataException("Expected an array of auction tuples.");
                }

                records.Add(ParseLuaTuple(text, tuple.Value, factionName));
            }
            catch (InvalidDataException exception) when (!throwOnMalformed)
            {
                logger.LogWarning(exception,
                    "Skipping malformed tuple {TupleNumber} in rope {RopeNumber} for {Faction}.",
                    tupleNumber, ropeNumber, factionName);
            }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException($"Invalid tuple {tupleNumber}. {exception.Message}", exception);
            }
        }
    }

    private static ParsedAuctionRecord ParseLuaTuple(string text, Match tuple, string factionName)
    {
        var fields = new Match[FieldCount];
        var count = 0;
        foreach (var field in ReadTable(text, tuple.Index))
        {
            if (count == FieldCount)
            {
                throw new InvalidDataException($"Expected exactly {FieldCount} fields.");
            }

            if (field.Name is not null || text[field.Value.Index] == '{')
            {
                throw new InvalidDataException($"Expected a scalar value at position {count + 1}.");
            }

            fields[count++] = field.Value;
        }

        if (count != FieldCount)
        {
            throw new InvalidDataException($"Expected exactly {FieldCount} fields. Found {count}.");
        }

        var itemLink = ReadString(fields[0], "item link");
        var id = ItemIdPattern.Match(itemLink);
        if (!id.Success || !int.TryParse(id.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var itemId)
            || itemId <= 0)
        {
            throw new InvalidDataException("The item link must contain a valid item ID.");
        }

        var epoch = ReadInt64(fields[7], "scan timestamp");
        DateTime scannedTimestamp;
        try
        {
            scannedTimestamp = DateTimeOffset.FromUnixTimeSeconds(epoch).UtcDateTime;
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException("The scan timestamp is out of range.", exception);
        }

        return new ParsedAuctionRecord(
            factionName,
            itemLink,
            itemId,
            ReadInt32(fields[1], "item level"),
            ReadInt32(fields[2], "item type"),
            ReadInt32(fields[3], "item subtype"),
            scannedTimestamp,
            ReadString(fields[8], "item name"),
            ReadInt32(fields[10], "quantity"),
            ReadInt64(fields[16], "buyout price"),
            IsQuoted(fields[19].ValueSpan) ? ReadString(fields[19], "seller name") : null,
            tuple.Value);
    }

    private static Match ReadRequiredTable(string text, int start, string name)
    {
        Match? table = null;
        foreach (var field in ReadTable(text, start))
        {
            if (field.Name != name)
            {
                continue;
            }

            if (table is not null || text[field.Value.Index] != '{')
            {
                throw new InvalidDataException($"Expected a single {name} table.");
            }

            table = field.Value;
        }

        return table ?? throw new InvalidDataException($"Missing {name} table.");
    }

    private static IEnumerable<(string? Name, Match Value)> ReadTable(string text, int start)
    {
        var position = SkipTrivia(text, start);
        if (position == text.Length || text[position] != '{')
        {
            throw new InvalidDataException("Expected a Lua table.");
        }

        position = SkipTrivia(text, position + 1);
        while (position < text.Length && text[position] != '}')
        {
            var name = FieldName.Match(text, position);
            if (name.Success)
            {
                position = SkipTrivia(text, position + name.Length);
            }

            var value = Value.Match(text, position);
            if (!value.Success)
            {
                throw new InvalidDataException("Invalid Lua table value.");
            }

            var key = name.Groups["key"];
            var fieldName = key.Success ? UnescapeLuaString(key.Value[1..^1]) : name.Groups["name"].Value;

            position = SkipTrivia(text, position + value.Length);
            if (position < text.Length && text[position] is ',' or ';')
            {
                position = SkipTrivia(text, position + 1);
            }
            else if (position == text.Length || text[position] != '}')
            {
                throw new InvalidDataException("Expected a separator or the end of the Lua table.");
            }

            yield return (name.Success ? fieldName : null, value);
        }

        if (position == text.Length)
        {
            throw new InvalidDataException("Unterminated Lua table.");
        }
    }

    private static int SkipTrivia(string text, int start) => start + Trivia.Match(text, start).Length;

    private static int ReadInt32(Match value, string field) =>
        int.TryParse(value.ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new InvalidDataException($"Expected a 32-bit integer for {field}.");

    private static long ReadInt64(Match value, string field) =>
        long.TryParse(value.ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new InvalidDataException($"Expected a 64-bit integer for {field}.");

    private static bool IsQuoted(ReadOnlySpan<char> value) => value[0] is '"' or '\'';

    private static string ReadString(Match value, string field) =>
        IsQuoted(value.ValueSpan)
            ? UnescapeLuaString(value.Value[1..^1])
            : throw new InvalidDataException($"Expected a string for {field}.");

    private static string UnescapeLuaString(string text) =>
        Escape.Replace(text, static match => DecodeEscape(match.Value));

    private static string DecodeEscape(string escape)
    {
        if (escape.Length == 1)
        {
            throw new InvalidDataException("Incomplete Lua string escape.");
        }

        return escape[1] switch
        {
            '"' or '\'' or '\\' => escape[1].ToString(),
            'a' => "\a",
            'b' => "\b",
            'f' => "\f",
            'n' or '\n' or '\r' => "\n",
            'r' => "\r",
            't' => "\t",
            'v' => "\v",
            'z' => "",
            'u' => DecodeUnicodeEscape(escape),
            'x' or >= '0' and <= '9' => DecodeByteEscapes(escape),
            _ => throw new InvalidDataException($"Invalid Lua string escape {escape}.")
        };
    }

    private static string DecodeUnicodeEscape(string escape)
    {
        if (escape.Length == 6 && escape[2] != '{')
        {
            return ((char)int.Parse(escape.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString();
        }

        if (escape.Length > 4 && escape[2] == '{'
            && int.TryParse(escape.AsSpan(3, escape.Length - 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                out var codePoint) && Rune.TryCreate(codePoint, out var rune))
        {
            return rune.ToString();
        }

        throw new InvalidDataException("Invalid Lua Unicode escape.");
    }

    private static string DecodeByteEscapes(string escape)
    {
        var escapes = ByteEscape.Matches(escape);
        if (escapes.Count == 0)
        {
            throw new InvalidDataException("Invalid Lua byte escape.");
        }

        var bytes = new byte[escapes.Count];
        for (var index = 0; index < escapes.Count; index++)
        {
            var literal = escapes[index].Groups[1].ValueSpan;
            var number = literal[0] == 'x'
                ? int.Parse(literal[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : int.Parse(literal, CultureInfo.InvariantCulture);
            if (number > byte.MaxValue)
            {
                throw new InvalidDataException("Lua byte escapes must be between 0 and 255.");
            }

            bytes[index] = (byte)number;
        }

        try
        {
            return Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }
}
