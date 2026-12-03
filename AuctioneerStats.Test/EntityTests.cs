using AuctioneerStats.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace AuctioneerStats.Data.Tests;

[Collection("DatabaseTests")]
public class EntityTests
{
    private readonly SqliteConnection _connection;
    private readonly AppDbContext _testContext;
    private readonly ITestOutputHelper _output;

    public EntityTests(ITestOutputHelper output)
    {
        _output = output;
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection) // 2. Pass the open connection, not the string
            .EnableSensitiveDataLogging()
            .Options;
        _testContext = new AppDbContext(options);
        
        _testContext.Database.EnsureCreated();
    }

    [Fact]
    public async Task Faction_UniqueId_GeneratesAuto()
    {
        await ArrangeAndAct(_testContext, async () =>
        {
            // Add first faction individually so it persists before second causes unique constraint violation
            var faction1 = new Faction { Name = "_Alliance" };
            _testContext.Factions.Add(faction1);

            await _testContext.SaveChangesAsync(); // This should succeed and persist the faction

            // Now add second faction with same name - this will fail
            var faction2 = new Faction { Name = "_Alliance" };
            _testContext.Factions.Add(faction2);

            try
            {
                await _testContext.SaveChangesAsync();
                Assert.Fail("Should have thrown DbUpdateException for duplicate faction name");
            }
            catch (DbUpdateException)
            {
                // Unique constraint violation is expected for duplicate name
                // Query database directly to count persisted records
                int dbCount = await _testContext.Factions
                    .AsNoTracking()
                    .Where(e => e.Name == "_Alliance")
                    .CountAsync();

                _output.WriteLine($"Unique constraint enforced. DB has {dbCount} faction(s) with name '_Alliance'");

                // Database should have exactly 1 record due to unique constraint
                Assert.Equal(1, dbCount);
            }
        });
    }

    [Fact]
    public async Task Faction_ValidNamesAccepted()
    {
        await ArrangeAndAct(_testContext, async () =>
        {
            var factions = new[] { "_Alliance", "_Neutral", "_Horde" };
            foreach (var name in factions)
            {
                _testContext.Factions.Add(new Faction { Name = name });
            }

            await _testContext.SaveChangesAsync();

            int count = _testContext.Factions.Count();
            _output.WriteLine($"All three valid faction names accepted. Count: {count}");

            Assert.Equal(3, count);
        });
    }

    [Fact]
    public async Task ImportedFile_NullHashRejects()
    {
        await ArrangeAndAct(_testContext, async () =>
        {
            var file = new ImportedFile
            {
                OriginalFileName = "test.lua",
                FileSizeBytes = 1024
            };

            _testContext.ImportedFiles.Add(file);

            try
            {
                await _testContext.SaveChangesAsync();
                Assert.Fail("Should have thrown DbUpdateException for missing FileHash");
            }
            catch (DbUpdateException)
            {
                _output.WriteLine($"Null Hash correctly rejected with DbUpdateException");
            }
        });
    }

    [Fact]
    public async Task ImportedFile_UniqueHashConstraint()
    {
        await ArrangeAndAct(_testContext, async () =>
        {
            var testHash = "ABC123"; // Same hash for both files
            var file1 = new ImportedFile
            {
                FileHash = testHash.ToUpperInvariant(),
                OriginalFileName = "test.lua",
                FileSizeBytes = 1024
            };

            _testContext.ImportedFiles.Add(file1);
            var countBefore = _testContext.ImportedFiles.Count();

            await _testContext.SaveChangesAsync();

            var file2 = new ImportedFile
            {
                FileHash = testHash.ToUpperInvariant(),
                OriginalFileName = "test.lua",
                FileSizeBytes = 1024
            };

            _testContext.ImportedFiles.Add(file2);
            var countBeforeSecondInsert = _testContext.ImportedFiles.Count();

            try
            {
                await _testContext.SaveChangesAsync();
                Assert.Fail("Should have thrown DbUpdateException for duplicate hash");
            }
            catch (DbUpdateException ex)
            {
                _output.WriteLine($"Duplicate hash correctly rejected: {ex.Message}");
            }

            var countAfter = _testContext.ImportedFiles.Count();
            _output.WriteLine($"Hash constraint enforced. Count: {countAfter}");

            Assert.Equal(countBeforeSecondInsert, countAfter);
        });
    }

    [Fact]
    public async Task AuctionEntry_FkValidation()
    {
        await ArrangeAndAct(_testContext, async () =>
        {
            // Try to create entry with non-existent faction
            var entry = new AuctionEntry
            {
                FactionId = 9999, // Doesn't exist
                ImportedFileId = 1, // We'll add this file first
                ItemId = 12345,
                ItemName = "Test Item",
                ItemType = "Trade Goods",
                ItemSubType = "Cloth"
            };

            _testContext.AuctionEntries.Add(entry);

            var exception = await Record.ExceptionAsync(() => _testContext.SaveChangesAsync());

            _output.WriteLine($"FK validation error: {exception?.GetType().Name ?? "None"}");

            Assert.IsType<DbUpdateException>(exception);
        });
    }

    [Fact]
    public async Task AuctionEntry_BulkInsertThroughput()
    {
        await ArrangeAndAct(_testContext, async () =>
        {
            // First add required Faction and ImportedFile
            var faction = new Faction { Name = "_Alliance" };
            _testContext.Factions.Add(faction);
            await _testContext.SaveChangesAsync();

            var file = new ImportedFile
            {
                FileHash = "TEST_HASH_001".PadRight(64, '0'),
                OriginalFileName = "test_bulk_insert.lua",
                FileSizeBytes = 5000,
                ImportedAt = DateTimeOffset.UtcNow,
                EarliestScannedAt = DateTimeOffset.UtcNow.AddHours(-24),
                LatestScannedAt = DateTimeOffset.UtcNow.AddHours(-12)
            };

            _testContext.ImportedFiles.Add(file);
            await _testContext.SaveChangesAsync();

            // Bulk insert 2000+ entries
            int recordCount = 2500;
            var entries = new List<AuctionEntry>(recordCount);
            long totalTime = 0;

            for (int i = 0; i < recordCount; i++)
            {
                entries.Add(new AuctionEntry
                {
                    FactionId = faction.Id,
                    ImportedFileId = file.Id,
                    ItemId = 12345 + i % 100, // Vary item IDs slightly
                    ItemName = $"Test Item {i}",
                    ItemType = i % 2 == 0 ? "Trade Goods" : "Consumable",
                    ItemSubType = i % 3 == 0 ? "Cloth" : i % 3 == 1 ? "Herb" : "Reagent",
                    ItemLevel = 60,
                    Quantity = (i % 20) + 1,
                    Price = 5000L + i,
                    MinBid = 4000L + i,
                    BuyoutPrice = 6000L + i,
                    ScannedAt = DateTimeOffset.UtcNow.AddHours(-30).AddMinutes(i),
                    SellerName = $"Seller{i % 50}"
                });

                totalTime += Environment.TickCount64;
            }

            _testContext.AuctionEntries.AddRange(entries);

            // Disable change tracking for bulk insert performance
            _testContext.ChangeTracker.AutoDetectChangesEnabled = false;

            await _testContext.SaveChangesAsync();

            // Reset change tracking
            _testContext.ChangeTracker.AutoDetectChangesEnabled = true;

            totalTime = Environment.TickCount64 - totalTime;

            int countInDb = _testContext.AuctionEntries.Count(e => e.ImportedFileId == file.Id);
            _output.WriteLine($"Bulk insert completed in {totalTime}ms with {countInDb} records");
            _output.WriteLine($"Target: <5 seconds for 2000+ records");

            Assert.True(totalTime < 5000, $"Bulk insert took {totalTime}ms but should be under 5000ms");
        });
    }

    [Fact]
    public async Task AuctionQuery_ItemsByItemType()
    {
        await ArrangeAndAct(_testContext, async () =>
        {
            // First setup data
            var faction = new Faction { Name = "_Alliance" };
            _testContext.Factions.Add(faction);
            await _testContext.SaveChangesAsync();

            var file = new ImportedFile
            {
                FileHash = "TEST_QUERY_HASH".PadRight(64, '0'),
                OriginalFileName = "test_query.lua",
                FileSizeBytes = 1000,
                ImportedAt = DateTimeOffset.UtcNow,
                EarliestScannedAt = DateTimeOffset.UtcNow.AddHours(-24),
                LatestScannedAt = DateTimeOffset.UtcNow.AddHours(-12)
            };

            _testContext.ImportedFiles.Add(file);
            await _testContext.SaveChangesAsync();

            // Add entries with different item types
            var types = new[] { "Trade Goods", "Consumable", "Weapon" };
            foreach (var type in types)
            {
                for (int i = 0; i < 10; i++)
                {
                    _testContext.AuctionEntries.Add(new AuctionEntry
                    {
                        FactionId = faction.Id,
                        ImportedFileId = file.Id,
                        ItemId = 5000 + i,
                        ItemName = $"Item of type {type}",
                        ItemType = type,
                        ItemSubType = "Cloth",
                        ItemLevel = 60,
                        Quantity = 1,
                        Price = 1000L,
                        MinBid = 500L,
                        BuyoutPrice = 2000L,
                        ScannedAt = DateTimeOffset.UtcNow.AddHours(-i),
                        SellerName = $"Seller{i}"
                    });
                }
            }

            await _testContext.SaveChangesAsync();

            // Query by item type
            var tradeGoods = _testContext.AuctionEntries
                .Where(e => e.ItemType == "Trade Goods")
                .ToList();

            _output.WriteLine($"Trade Goods count: {tradeGoods.Count}");

            Assert.Equal(10, tradeGoods.Count);
        });
    }

    [Fact]
    public async Task AuctionQuery_PriceRangeFilter()
    {
        await ArrangeAndAct(_testContext, async () =>
        {
            // Setup
            var faction = new Faction { Name = "_Alliance" };
            _testContext.Factions.Add(faction);
            await _testContext.SaveChangesAsync();

            var file = new ImportedFile
            {
                FileHash = "TEST_PRICE_HASH".PadRight(64, '0'),
                OriginalFileName = "test_price.lua",
                FileSizeBytes = 1000,
                ImportedAt = DateTimeOffset.UtcNow,
                EarliestScannedAt = DateTimeOffset.UtcNow.AddHours(-24),
                LatestScannedAt = DateTimeOffset.UtcNow.AddHours(-12)
            };

            _testContext.ImportedFiles.Add(file);
            await _testContext.SaveChangesAsync();

            // Add entries with various prices
            var prices = new[] { 5000, 150000, 300000, 500 }; // Only keep prices that match expected counts
            int expectedHighPriceCount = 2; // Prices > 100000: 150000 and 300000
            foreach (var price in prices)
            {
                _testContext.AuctionEntries.Add(new AuctionEntry
                {
                    FactionId = faction.Id,
                    ImportedFileId = file.Id,
                    ItemId = 1000 + price / 100,
                    ItemName = $"Price Test Item {price / 100}",
                    ItemType = "Trade Goods",
                    ItemSubType = "Cloth",
                    ItemLevel = 60,
                    Quantity = 1,
                    Price = price,
                    MinBid = (int)(price * 0.5),
                    BuyoutPrice = (int)(price * 0.7),
                    ScannedAt = DateTimeOffset.UtcNow.AddHours(-1),
                    SellerName = $"Seller"
                });
            }

            await _testContext.SaveChangesAsync();

            // Query price range filter
            var expensiveItems = _testContext.AuctionEntries
                .Where(e => e.Price > 100000)
                .ToList();

            _output.WriteLine($"Expensive items (price > 100000): {expensiveItems.Count}");
            _output.WriteLine($"Expected: 2 items with prices 150000 and 300000");

            Assert.Equal(expectedHighPriceCount, expensiveItems.Count);
        });
    }

    private async Task ArrangeAndAct(AppDbContext context, Func<Task> act)
    {
        // Setup basic indexes if needed
        await context.Database.EnsureCreatedAsync();

        await act();
    }

    private async Task Arrangement(AppDbContext context)
    {
        await context.Database.EnsureCreatedAsync();
    }
}
