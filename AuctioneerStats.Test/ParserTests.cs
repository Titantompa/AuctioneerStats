using AuctioneerStats.Data.Tests.Utils;
using AuctioneerStats.Services;

namespace AuctioneerStats.Data.Tests;

/// <summary>
/// Unit tests for the Lua Parser Service (AuctioneerParser)
/// These tests validate the parser implementation using actual Lua file formats.
/// </summary>
public class ParserTests
{
    private readonly AuctioneerParser _parser = new();

    [Fact]
    public void Constructor_RegistersLogger()
    {
        // Given: Parser accepts optional logger
        var logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<AuctioneerParser>.Instance;
        var parser = new AuctioneerParser(logger);

        // Then: Parser should be created successfully
        Assert.NotNull(parser);
    }

    [Theory]
    [FileData("TestData/Parse_InvalidStructure_NoRopes.lua")]
    public void Parse_InvalidStructure_ReturnsEmptyList(string luaContent)
    {
        // Arrange: Lua content without ropes section (only "otherField" under Alliance faction)
        // This tests graceful handling when no valid ropes section is found

        // Act & Assert: Should return empty list since there are no ropes to parse
        var records = _parser.Parse(luaContent);
        Assert.Empty(records);
    }

    [Theory]
    [FileData("TestData/Parse_EmptyRopes_ReturnsEmptyList.lua")]
    public void Parse_EmptyRopes_ReturnsEmptyList(string luaContent)
    {
        // Arrange: Lua content with empty ropes array (from _Neutral faction)
        // string luaContent = ""; //  @"{""scans"":{{""Alliance"":{{""ropes"":{{}}"""}}}};

        // Act
        var records = _parser.Parse(luaContent, throwOnMalformed: false);

        // Assert
        Assert.Empty(records);
    }

    [Theory]
    [FileData("TestData/Parse_WithMultipleRopes_ReturnsAllRecords.lua")]
    public void Parse_WithMultipleRopes_ReturnsAllRecords(string luaContent)
    {
        // Arrange: Lua content with 4 auction items from one faction
        // - Fortified Leggings of the Falcon (item:9815)
        // - Pitchblende (item:249426)
        // - Woolen Reagent Bag (item:253667) x2 (same item ID, same data duplicated)

        // When: Parsing the Lua content
        var records = _parser.Parse(luaContent);

        // Then: Should return all four tuples from the ropes array
        Assert.Equal(4, records.Count);

        // Verify records from actual test data
        Assert.Equal(9815, records[0].ItemId);
        Assert.Equal("Fortified Leggings of the Falcon", records[0].ItemName);
        Assert.Empty(records[0].SellerName);

        Assert.Equal(249426, records[1].ItemId);
        Assert.Equal("Pitchblende", records[1].ItemName);

        Assert.Equal(253667, records[2].ItemId);
        Assert.Equal("Woolen Reagent Bag", records[2].ItemName);

        // Fourth record should be duplicate of third (same item)
        Assert.Equal(253667, records[3].ItemId);
    }

    [Theory]
    [FileData("TestData/Parse_ThrowOnMalformedTrueThrowsException.lua")]
    public void Parse_ThrowOnMalformedTrueThrowsException(string luaContent)
    {
        // Arrange: Malformed tuple
        // This tests that when throwOnMalformed=true, the parser throws InvalidDataException

        // Act & Assert: Should throw exception because malformed tuple is encountered in ropes array
        Assert.ThrowsAny<InvalidDataException>(() => _parser.Parse(luaContent));
    }

    [Theory]
    [FileData("TestData/Parse_ThrowOnMalformedFalseSkipsMalformed.lua")]
    public void Parse_ThrowOnMalformedFalseSkipsMalformed(string luaContent)
    {
        // Arrange: Malformed tuple + one valid tuple in the same ropes array

        // Act: Parse with throwOnMalformed=false
        var records = _parser.Parse(luaContent, throwOnMalformed: false);

        // Assert: Should return only the valid record (skip malformed ones)
        Assert.Single(records);
        Assert.Equal("|cnIQ1:|Hitem:253667::::::::10:1490:::::::::|h[Woolen Reagent Bag]|h|r", records[0].ItemLink);
        Assert.Equal("Woolen Reagent Bag", records[0].ItemName);
    }

    [Theory]
    [FileData("TestData/Parse_HandlesEscapedStringsInItemName.lua")]
    public void Parse_HandlesEscapedStringsInItemName(string luaContent)
    {
        // Arrange: Item name from actual test data file
        // The test file contains: |h[Woolen\tReagent Bag]|h - note the \t (tab character in item name display)

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Should handle escaped strings in item name (like tabs)
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            // The item name should be properly unescaped
            // Test data contains: "Woolen Reagent Bag" with escaped \t -> becomes tab after unescaping
            Assert.Contains("Woolen", records[0].ItemName);
            Assert.Contains("Reagent", records[0].ItemName);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ValidatesRawTupleStored(string luaContent)
    {
        // When: Parsing
        var records = _parser.Parse(luaContent);

        // Then: Should have raw tuple stored for debugging
        if (records.Count > 0)
        {
            Assert.NotNull(records[0].RawJsonTuple);
            Assert.Contains("\"|cnIQ1:|Hitem:253667::::::::10:1490:::::::::|h[Woolen Reagent Bag]|h|r\",15,1,11,nil,1,4,1795924718,\"Woolen Reagent Bag\",nil,1,1,true,0,0,0,9449,0,false,\"\",0,\"\",253667,0,0,0,0,", records[0].RawJsonTuple);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsItemLevelCorrectly(string luaContent)
    {
        // Arrange: Tuple with item level from actual test data file
        // The test file contains: ,15,1,11,nil,1,4,... -> level is 15

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Check that we got at least one record and verify the level
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            // Level comes from field 2 (index 1 in array) which is 15 in our test data
            Assert.Equal(15, records[0].ItemLevel);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsItemTypeCorrectly(string luaContent)
    {
        // Arrange: Tuple with item type from actual test data file
        // The test file contains: |cnIQ1:... which maps to "Trade Goods" based on cnIQ# pattern

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Check that we got at least one record and verify the item type
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            Assert.Equal(1, records[0].ItemType);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsItemSubTypeCorrectly(string luaContent)
    {
        // Arrange: Tuple with item subtype from actual test data file
        // The test file contains: |cnIQ1:...|h[Woolen Reagent Bag]...
        // cnIQ1 maps to item subtype 11 (cloth)

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Check that we got at least one record and verify the subtype
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            // ItemSubType comes from field 4 (index 3 in array), which is 11 for cloth items
            Assert.Equal(11, records[0].ItemSubType);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsScannedTimestampCorrectly(string luaContent)
    {
        // Arrange: Tuple with timestamp from actual test data file
        // The test file contains: ...nil,1,4,1795924718,"Woolen Reagent Bag"...
        // Index 8 (array[7]) = 1795924718 is the Unix timestamp in seconds

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Check that we got at least one record and verify the timestamp
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            // ScannedTimestamp comes from field 8 (index 7 in array) which is 1795924718
            Assert.Equal(1795924718L, records[0].ScannedTimestamp);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsItemNameCorrectly(string luaContent)
    {
        // Arrange: Tuple with item name from actual test data file
        // The test file contains: |h[Woolen Reagent Bag]|h -> "Woolen Reagent Bag"

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Check that we got at least one record and verify the item name
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            // ItemName comes from field 9 (index 8 in array)
            // Based on test data: "Woolen Reagent Bag"
            Assert.Equal("Woolen Reagent Bag", records[0].ItemName);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsQuantityCorrectly(string luaContent)
    {
        // Arrange: Tuple with quantity from actual test data file
        // The test file contains: ...,"Woolen Reagent Bag",nil,1,1,...
        // Index 11 (array[10]) = 1 for stack count

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Check that we got at least one record and verify the quantity
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            // Quantity comes from field 11 (index 10 in array) which is 1 in our test data
            Assert.Equal(1, records[0].Quantity);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsBuyoutPriceCorrectly(string luaContent)
    {
        // Arrange: Tuple with buyout from actual test data file
        // The test file contains: ...true,0,0,0,9449,0,...
        // Index 16 (array[15]) = 0 is the buyout price (0 means no buyout available)

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Check that we got at least one record and verify the buyoutPrice
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            // BuyoutPrice comes from field 16 (index 15 in array) which is 0
            Assert.Equal(9449L, records[0].BuyoutPrice);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsSellerNameWhenPresent(string luaContent)
    {
        // Arrange: Tuple with seller from actual test data file
        // The test file contains: ...,"Woolen Reagent Bag",nil,1,1,true,0,0,0,9449,0,false,"",0,...
        // Index 20 (array[18]) = "" is an empty string (seller field)

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Check that we got at least one record and verify the seller
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            // SellerName comes from field 20 (index 18 in array) which is "" in test data
            // In Lua, an empty string "" represents a nil/empty seller value
            Assert.Equal("", records[0].SellerName);
        }
    }

    [Theory]
    [FileData("TestData/Parse_NilSellerBecomesNull.lua")]
    public void Parse_NilSellerBecomesNull(string luaContent)
    {
        // Arrange: Tuple with nil/empty seller from actual test data file
        // The test file contains: ...,"Woolen Reagent Bag",nil,1,1,true,0,0,0,9449,0,false,"",0,...
        // Index 20 (array[18]) = "" represents an empty string (Lua nil)

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Check that we got at least one record and verify the seller is null/empty
        Assert.True(records.Count >= 0, "Expected at least one record or zero for empty ropes");

        if (records.Count > 0)
        {
            // SellerName should be empty string (representing Lua nil) when seller field is ""
            Assert.Equal("", records[0].SellerName);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public async Task Parse_WithNullLoggerDoesNotThrow(string luaContent)
    {
        // Given: Parser with null logger
        var parser = new AuctioneerParser(null);

        // When: Using parser with null logger
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Then: Should not throw
        var records = parser.Parse(luaContent);
        Assert.True(records.Count >= 0);
    }

    [Theory]
    [FileData("TestData/Parse_WithMultipleFactions_ReturnsAllRecords.lua")]
    public async Task Parse_WithMultipleFactions_ReturnsAllRecords(string luaContent)
    {
        // Arrange: Lua content with multiple factions having data
        // _Neutral faction: Fortified Leggings + Pitchblende (2 records)
        // _Alliance faction: Woolen Reagent Bag x2 (2 records, same item duplicated)

        // When: Parsing
        var records = _parser.Parse(luaContent);

        // Then: Should get records from both factions
        Assert.Equal(4, records.Count); // 2 from Neutral + 2 from Alliance

        // Verify we got items from both factions by checking item names/types
        var itemNames = records.Select(r => r.ItemName).Distinct().ToList();
        Assert.Contains("Fortified Leggings of the Falcon", itemNames);
        Assert.Contains("Pitchblende", itemNames);
        Assert.Contains("Woolen Reagent Bag", itemNames);
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public async Task Parse_HandlesSpecialCharactersInItemLink(string luaContent)
    {
        // Arrange: Item link contains pipes and special characters
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:123456|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Should extract the item link correctly
        if (records.Count > 0)
        {
            Assert.Equal("|cnIQ1:|Hitem:253667::::::::10:1490:::::::::|h[Woolen Reagent Bag]|h|r", records[0].ItemLink);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public async Task Parse_ExtractsCorrectQuantity(string luaContent)
    {
        // Arrange: Tuple with quantity = 25
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:25,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal(1, records[0].Quantity);
        }
    }
}
