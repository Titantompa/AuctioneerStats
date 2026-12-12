using AutoTest.Utils;
using Core.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using static AutoTest.StatisticsCacheTestRows;

namespace AutoTest;

public sealed class AuctionStatisticsCacheTests
{
    [Fact]
    public async Task BothCachesPreserveExactUtcBoundsAndStatistics()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var writer = database.CreateDbContext();
        writer.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        // A seven-day local interval that crosses the spring clock change is 167 UTC hours.
        var start = new DateTime(2026, 3, 25, 23, 0, 0, DateTimeKind.Utc).AddTicks(123);
        var end = start.AddHours(167);
        writer.ItemTimeSlotStatCache.Add(ItemSlot(start, end));
        writer.ScreenerSlotStatCache.AddRange(ScreenerSlot(start, end, spread: 19.875m),
            ScreenerSlot(start, end, itemId: 2));
        await writer.SaveChangesAsync();

        await using var reader = database.CreateDbContext();
        var itemSlot = await reader.ItemTimeSlotStatCache.SingleAsync();
        var screeners = await reader.ScreenerSlotStatCache.OrderBy(slot => slot.ItemId).ToArrayAsync();
        AssertBounds(itemSlot.StartUtc, itemSlot.EndUtc);
        Assert.All(screeners, slot => AssertBounds(slot.StartUtc, slot.EndUtc));
        Assert.Equal((100L, 110L, 120L, 130L, 2, 5.5), (itemSlot.MinimumUnitPriceCopper,
            itemSlot.P5UnitPriceCopper, itemSlot.P25UnitPriceCopper, itemSlot.MedianUnitPriceCopper,
            itemSlot.SnapshotCount, itemSlot.AvgListedUnits));
        Assert.Equal((100L, 120L), (screeners[0].LowestHourlyP5Copper, screeners[0].HighestHourlyP5Copper));
        Assert.Equal(19.875m, screeners[0].SpreadPercentage);
        Assert.Null(screeners[1].SpreadPercentage);

        void AssertBounds(DateTime actualStart, DateTime actualEnd)
        {
            Assert.Equal(start, actualStart);
            Assert.Equal(end, actualEnd);
            Assert.Equal(DateTimeKind.Utc, actualStart.Kind);
            Assert.Equal(DateTimeKind.Utc, actualEnd.Kind);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachCacheEnforcesUniquenessAcrossTheFullKey(bool screener)
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        db.AuctionHouses.AddRange(new AuctionHouse { Region = "eu", HouseId = 123 },
            new AuctionHouse { Region = "eu", HouseId = 124 }, new AuctionHouse { Region = "us", HouseId = 123 });
        var end = new DateTime(2026, 5, 9, 0, 0, 0, DateTimeKind.Utc);
        var start = end.AddHours(-1);
        AddSlot(start, end);
        AddSlot(end.AddDays(-7), end);
        AddSlot(end.AddDays(-30), end);
        AddSlot(start, end.AddHours(1));
        AddSlot(start, end, itemId: 2);
        AddSlot(start, end, houseId: 124);
        AddSlot(start, end, region: "us");
        Assert.Equal(10, await db.SaveChangesAsync());

        AddSlot(start, end);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(2067, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);

        void AddSlot(DateTime from, DateTime to, string region = "eu", int houseId = 123, int itemId = 1)
        {
            if (screener)
                db.ScreenerSlotStatCache.Add(ScreenerSlot(from, to, region, houseId, itemId));
            else
                db.ItemTimeSlotStatCache.Add(ItemSlot(from, to, region, houseId, itemId));
        }
    }

    [Theory]
    [InlineData(nameof(CommoditySnapshot))]
    [InlineData(nameof(ItemTimeSlotStatCache))]
    [InlineData(nameof(ScreenerSlotStatCache))]
    public async Task EachDependentRequiresAndProtectsItsHouse(string dependent)
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        var start = new DateTime(2026, 5, 8, 0, 0, 0, DateTimeKind.Utc);
        db.AuctionHouses.Add(new AuctionHouse { Region = "us", HouseId = 123 });
        await db.SaveChangesAsync();

        db.Add(dependent switch
        {
            nameof(CommoditySnapshot) => new CommoditySnapshot
            {
                Region = "eu", HouseId = 123, Ruleset = 15, HouseName = "Auction House", DownloadedUtc = start
            },
            nameof(ItemTimeSlotStatCache) => (object)ItemSlot(start, start.AddHours(1)),
            _ => ScreenerSlot(start, start.AddHours(1))
        });
        var insertError = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(787, Assert.IsType<SqliteException>(insertError.InnerException).SqliteExtendedErrorCode);

        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        await db.SaveChangesAsync();
        var deleteError = await Assert.ThrowsAsync<SqliteException>(() =>
            db.AuctionHouses.Where(house => house.Region == "eu").ExecuteDeleteAsync());
        Assert.Contains("FOREIGN KEY constraint failed", deleteError.Message);
        Assert.Equal(2, await db.AuctionHouses.CountAsync());
    }
}

internal static class StatisticsCacheTestRows
{
    internal static ItemTimeSlotStatCache ItemSlot(DateTime start, DateTime end,
        string region = "eu", int houseId = 123, int itemId = 1) => new()
    {
        Region = region, HouseId = houseId, ItemId = itemId, StartUtc = start, EndUtc = end,
        MinimumUnitPriceCopper = 100, P5UnitPriceCopper = 110, P25UnitPriceCopper = 120, MedianUnitPriceCopper = 130,
        SnapshotCount = 2, AvgListedUnits = 5.5
    };

    internal static ScreenerSlotStatCache ScreenerSlot(DateTime start, DateTime end,
        string region = "eu", int houseId = 123, int itemId = 1, decimal? spread = null) => new()
    {
        Region = region, HouseId = houseId, ItemId = itemId, StartUtc = start, EndUtc = end,
        LowestHourlyP5Copper = 100, HighestHourlyP5Copper = 120, SpreadPercentage = spread
    };
}
