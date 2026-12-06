using System.Text;
using AuctioneerStats.Services;
using AutoTest.Utils;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoTest;

public class AuctioneerParserTests
{
    private readonly AuctioneerParser _parser = new(NullLogger<AuctioneerParser>.Instance);

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public async Task ParseAsync_ExtractsForeverFieldsAndLeavesStreamOpen(string lua)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(lua));

        var scan = await _parser.ParseAsync(stream);
        var record = Assert.Single(scan.Records);

        Assert.Equal("1.4", scan.FileVersion);
        Assert.True(stream.CanRead);
        Assert.Equal("_Alliance", record.FactionName);
        Assert.Equal("|cnIQ1:|Hitem:253667::::::::10:1490:::::::::|h[Woolen Reagent Bag]|h|r", record.ItemLink);
        Assert.Equal(253667, record.ItemId);
        Assert.Equal(15, record.ItemLevel);
        Assert.Equal(1, record.ItemType);
        Assert.Equal(11, record.ItemSubType);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1795924718).UtcDateTime, record.ScannedTimestamp);
        Assert.Equal(DateTimeKind.Utc, record.ScannedTimestamp.Kind);
        Assert.Equal("Woolen Reagent Bag", record.ItemName);
        Assert.Equal(1, record.Quantity);
        Assert.Equal(9449, record.BuyoutPrice);
        Assert.Equal("", record.SellerName);
        Assert.StartsWith("{\"" + record.ItemLink + "\",15,1,11,nil,", record.RawJsonTuple);
        Assert.EndsWith(",253667,0,0,0,0,}", record.RawJsonTuple);
    }

    [Theory]
    [FileData("TestData/Parse_WithMultipleFactions_ReturnsAllRecords.lua")]
    public void Parse_PreservesFactionPerRecord(string lua)
    {
        var records = _parser.Parse(lua).Records;

        Assert.Equal(new[] { "_Neutral", "_Neutral", "_Alliance", "_Alliance" },
            records.Select(record => record.FactionName));
        Assert.Equal(new[] { 9815, 249426, 253667, 253667 }, records.Select(record => record.ItemId));
    }

    [Theory]
    [FileData("TestData/Parse_WithMultipleRopes_ReturnsAllRecords.lua")]
    public void Parse_ReadsAllRopesInOrder(string lua)
    {
        var records = _parser.Parse(lua).Records;

        Assert.Equal(new long[] { 1890, 25788, 9449, 9449 }, records.Select(record => record.BuyoutPrice));
        Assert.Equal(new[] { 1, 6, 1, 1 }, records.Select(record => record.Quantity));
    }

    [Theory]
    [FileData("TestData/Parse_EmptyRopes_ReturnsEmptyList.lua")]
    public void Parse_ReturnsFileVersionForEmptyRopes(string lua)
    {
        var scan = _parser.Parse(lua);

        Assert.Equal("1.4", scan.FileVersion);
        Assert.Empty(scan.Records);
    }

    [Theory]
    [FileData("TestData/Parse_HandlesEscapedStringsInItemName.lua")]
    public void Parse_DecodesTabs(string lua) =>
        Assert.Equal("Woolen\tReagent Bag", Assert.Single(_parser.Parse(lua).Records).ItemName);

    [Theory]
    [FileData("TestData/Parse_NilSellerBecomesNull.lua")]
    public void Parse_PreservesNilSellerAsNull(string lua) =>
        Assert.Null(Assert.Single(_parser.Parse(lua).Records).SellerName);

    [Theory]
    [FileData("TestData/Parse_InvalidStructure_NoRopes.lua")]
    [FileData("TestData/Parse_ThrowOnMalformedTrueThrowsException.lua")]
    [FileData("TestData/Parse_ThrowOnMalformedFalseSkipsMalformed.lua")]
    [FileData("TestData/Parse_ValidatesRequiredFields.lua")]
    public void Parse_RejectsMalformedInputByDefault(string lua) =>
        Assert.Throws<InvalidDataException>(() => _parser.Parse(lua));

    [Theory]
    [FileData("TestData/Parse_ThrowOnMalformedFalseSkipsMalformed.lua")]
    public void Parse_CanSkipMalformedRecordsWhenExplicitlyRequested(string lua) =>
        Assert.Equal(253667, Assert.Single(_parser.Parse(lua, throwOnMalformed: false).Records).ItemId);

    [Theory]
    [InlineData("1.5", true)]
    [InlineData("2.12", false)]
    public void Parse_ReportsUnsupportedVersionBeforeReadingScans(string version, bool throwOnMalformed)
    {
        var lua = $$"""AucScanData = { ["Version"] = {{version}}, ["scans"] = false }""";

        var error = Assert.Throws<UnsupportedScanVersionException>(() => _parser.Parse(lua, throwOnMalformed));

        Assert.Equal(version, error.DetectedVersion);
    }

    [Theory]
    [InlineData("")]
    [InlineData("""["Version"] = "1.4",""")]
    [InlineData("""["Version"] = 1.5oops,""")]
    [InlineData("""["Version"] = 1.4, ["Version"] = 1.4,""")]
    public void Parse_RejectsMissingOrMalformedVersion(string versionField)
    {
        var lua = $$"""AucScanData = { {{versionField}} ["scans"] = {} }""";

        Assert.Throws<InvalidDataException>(() => _parser.Parse(lua, throwOnMalformed: false));
    }

    [Theory]
    [InlineData("0,0,0", 26)]
    [InlineData("0,0,0,0,0", 28)]
    public void Parse_RejectsWrongFieldCountAfterAValidTuple(string seedFields, int fieldCount)
    {
        var valid = CreateTuple("Wool", "0,0,0,0");
        var malformed = CreateTuple("Wool", seedFields);

        var error = Assert.Throws<InvalidDataException>(() => _parser.Parse(CreateLua(valid, malformed)));

        Assert.Contains("Invalid tuple 2", error.Message);
        Assert.Contains("Expected exactly 27 fields", error.Message);
        if (fieldCount < 27)
        {
            Assert.Contains($"Found {fieldCount}", error.Message);
        }
    }

    [Fact]
    public void Parse_DecodesBothStringLayersAndKeepsTupleDelimitersInsideNames()
    {
        var tuple = CreateTuple("""Wool, {\"Bag\"} \\ \u2603 \u{1F600} \195\169 \x21 \n\t\r""", "0,0,0,0");

        var record = Assert.Single(_parser.Parse(CreateLua(tuple)).Records);

        Assert.Equal("Wool, {\"Bag\"} \\ ☃ 😀 é ! \n\t\r", record.ItemName);
        Assert.Equal(tuple, record.RawJsonTuple);
    }

    private static string CreateTuple(string name, string seedFields) =>
        $$"""{"|Hitem:253667:|h[Wool]|h",15,1,11,nil,1,4,1795924718,"{{name}}",nil,1,1,true,0,0,0,9449,0,false,nil,0,"",253667,{{seedFields}},}""";

    private static string CreateLua(params string[] tuples)
    {
        var rope = ("return {" + string.Join(",", tuples) + ",}")
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"");
        return $$"""AucScanData = { ["Version"] = 1.4, ["scans"] = { ["_Alliance"] = { ["ropes"] = { "{{rope}}", }, }, }, }""";
    }
}
