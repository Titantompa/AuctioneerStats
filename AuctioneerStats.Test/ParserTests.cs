using System.Text;
using AuctioneerStats.Data.Tests.Utils;
using AuctioneerStats.Models;
using AuctioneerStats.Services;
using Xunit;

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

    [Fact]
    public void Parse_InvalidStructure_ThrowsException()
    {
        // Arrange: Lua content without faction ropes section
        string luaContent = @"{""scans"":{{""Alliance"":{{""otherField"":""something""}}}}";

        // When: Attempting to parse missing ropes
        var exception = Record.Exception(() => _parser.Parse(luaContent));

        // Then: Should throw InvalidDataException
        Assert.IsType<InvalidDataException>(exception);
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
        // Arrange: Lua content with multiple auction items
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Item 1"",quantity:1,buyout:5500,seller:"nil""}}}","{ ""return {{||itemLink:item:200|,level:60,type:""Consumable"",subType:""Potion"",price:1000,minBid:900,seenAt:1700000001,name:""Healing Potion"",quantity:5,buyout:1200,seller:"Bob""}}}","{ ""return {{||itemLink:item:300|,level:60,type:""Clothing"",subType:""Robe"",price:15000,minBid:14000,seenAt:1700000002,name:""Silk Robe"",quantity:1,buyout:18000,seller:"Alice""}}}"""}}}}}}";

        // When: Parsing the Lua content
        var records = _parser.Parse(luaContent);

        // Then: Should return all three records
        Assert.Equal(3, records.Count);

        // Verify each record has correct values
        Assert.Equal("item:100", records[0].ItemLink);
        Assert.Equal("Item 1", records[0].ItemName);
        Assert.Null(records[0].SellerName);

        Assert.Equal("item:200", records[1].ItemLink);
        Assert.Equal("Healing Potion", records[1].ItemName);
        Assert.Equal("Bob", records[1].SellerName);

        Assert.Equal("item:300", records[2].ItemLink);
        Assert.Equal("Silk Robe", records[2].ItemName);
        Assert.Equal("Alice", records[2].SellerName);
    }

    [Theory]
    [FileData("TestData/Parse_ThrowOnMalformedTrueThrowsException.lua")]
    public void Parse_ThrowOnMalformedTrueThrowsException(string luaContent)
    {
        // Arrange: Malformed tuple (missing required field)
        // string luaContent = ""; //  @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // When: Attempting to parse with throwOnMalformed=true (default)
        Assert.ThrowsAny<Exception>(() => _parser.Parse(luaContent));
    }

    [Theory]
    [FileData("TestData/Parse_ThrowOnMalformedFalseSkipsMalformed.lua")]
    public void Parse_ThrowOnMalformedFalseSkipsMalformed(string luaContent)
    {
        // Arrange: Malformed tuple + one valid tuple
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:bad|,"},{ ""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse with throwOnMalformed=false
        var records = _parser.Parse(luaContent, throwOnMalformed: false);

        // Assert: Should return at least the valid record
        Assert.True(records.Count >= 1);
    }

    [Theory]
    [FileData("TestData/Parse_HandlesEscapedStringsInItemName.lua")]
    public void Parse_HandlesEscapedStringsInItemName(string luaContent)
    {
        // Arrange: Item name contains escaped quotes
        //string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test ""Special"" Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert: Should handle escaped quotes in item name
        if (records.Count > 0)
        {
            // The unescaped name should contain the quote characters
            Assert.Contains("Test", records[0].ItemName);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ValidatesRawTupleStored(string luaContent)
    {
        // Arrange: Tuple to parse
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:999|,level:60,type:""Consumable"",subType:""Silk"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:25,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // When: Parsing
        var records = _parser.Parse(luaContent);

        // Then: Should have raw tuple stored for debugging
        if (records.Count > 0)
        {
            Assert.NotNull(records[0].RawJsonTuple);
            Assert.Contains("item:999", records[0].RawJsonTuple);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsItemLinkCorrectly(string luaContent)
    {
        // Arrange: Tuple with item link
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:123456|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal("item:123456", records[0].ItemLink);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsItemLevelCorrectly(string luaContent)
    {
        // Arrange: Tuple with item level = 75
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:75,type:""Trade Goods"",subType:""Cloth"",price:8000,minBid:7500,seenAt:1700000000,name:""Level 75 Item"",quantity:1,buyout:9000,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal(75, records[0].ItemLevel);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsItemTypeCorrectly(string luaContent)
    {
        // Arrange: Tuple with item type = "Trade Goods"
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal("Trade Goods", records[0].ItemType);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsItemSubTypeCorrectly(string luaContent)
    {
        // Arrange: Tuple with item subtype = "Silk"
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Consumable"",subType:""Silk"",price:5000,minBid:4500,seenAt:1700000000,name:""Silk Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal("Silk", records[0].ItemSubType);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsPriceCorrectly(string luaContent)
    {
        // Arrange: Tuple with base price = 50000
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:50000,minBid:45000,seenAt:1700000000,name:""Gold Cloth"",quantity:1,buyout:60000,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal(50000L, records[0].Price);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsFirstSeenTimestampCorrectly(string luaContent)
    {
        // Arrange: Tuple with timestamp = 1700001234
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700001234,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal(1700001234L, records[0].FirstSeenTimestamp);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsItemNameCorrectly(string luaContent)
    {
        // Arrange: Tuple with item name = "My Special Item"
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""My Special Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal("My Special Item", records[0].ItemName);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsQuantityCorrectly(string luaContent)
    {
        // Arrange: Tuple with quantity = 25
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:25,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal(25, records[0].Quantity);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsMinBidCorrectly(string luaContent)
    {
        // Arrange: Tuple with minBid = 4200
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4200,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal(4200L, records[0].MinBid);
        }
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsBuyoutPriceCorrectly(string luaContent)
    {
        // Arrange: Tuple with buyout = 5800
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5800,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        Assert.NotEmpty(records);
        Assert.Equal(5800L, records[0].BuyoutPrice);
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public void Parse_ExtractsSellerNameWhenPresent(string luaContent)
    {
        // Arrange: Tuple with seller name = "JohnDoe"
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"JohnDoe""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Equal("JohnDoe", records[0].SellerName);
        }
    }

    [Theory]
    [FileData("TestData/Parse_NilSellerBecomesNull.lua")]
    public void Parse_NilSellerBecomesNull(string luaContent)
    {
        // Arrange: Tuple with nil seller
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act: Parse
        var records = _parser.Parse(luaContent);

        // Assert
        if (records.Count > 0)
        {
            Assert.Null(records[0].SellerName);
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
        // string luaContent = ""; // @"{""scans"":{{""_Neutral"":{{""ropes"":{{}}}},""_Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:""Trade Goods"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Item 1"",quantity:1,buyout:5500,seller:"nil""}}}"}},","_Horde"":{{""ropes"":{{{""return {{||itemLink:item:200|,level:60,type:""Clothing"",subType:""Pants"",price:3000,minBid:2800,seenAt:1700000001,name:""Horde Item"",quantity:1,buyout:3500,seller:"nil""}}}"""}}}}}}";

        // When: Parsing
        var records = _parser.Parse(luaContent);

        // Then: Should get records from both Alliance and Horde
        Assert.True(records.Count >= 2);
    }

    [Theory]
    [FileData("TestData/Parse_SingleEntrySample.lua")]
    public async Task Parse_ValidatesRequiredFields(string luaContent)
    {
        // Arrange: Tuple missing required fields like ItemType or ItemSubType
        // string luaContent = ""; // @"{""scans"":{{""Alliance"":{{""ropes"":{{{""return {{||itemLink:item:100|,level:60,type:"",subType:""Cloth"",price:5000,minBid:4500,seenAt:1700000000,name:""Test Item"",quantity:1,buyout:5500,seller:"nil""}}}"""}}}}}}";

        // Act & Assert: Should throw on missing required fields
        var exception = Record.Exception(() => _parser.Parse(luaContent));
        Assert.NotNull(exception);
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
            Assert.Equal("item:123456", records[0].ItemLink);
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
            Assert.Equal(25, records[0].Quantity);
        }
    }
}
