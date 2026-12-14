using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WoWAHStats.Services;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task LooksUpObservedItemsByLiteralNameAndCategoryInTheSelectedHouse()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);

        db.BattleNetItems.AddRange(
            CatalogItem(1, "Étoile %_ Dust", 7, 9),
            CatalogItem(2, "Étoile XY Dust", 7, 8),
            CatalogItem(3, "Étoile %_ Bar", 8, 9),
            CatalogItem(4, "Étoile %_ Hide", 7, 9),
            CatalogItem(5, "Étoile %_ Ore", 7, 9),
            CatalogItem(6, "Étoile %_ Seed", 7, 9, region: "us"),
            CatalogItem(7, "Étoile %_ Cloth", 7, 9, locale: "en_US"),
            CatalogItem(8, "Étoile %_ Wood", 7, 9),
            CatalogItem(1, "US Dust", 8, 9, region: "us"));
        db.AuctionHouses.AddRange(
            new AuctionHouse { Region = "eu", HouseId = 123 },
            new AuctionHouse { Region = "eu", HouseId = 124 },
            new AuctionHouse { Region = "us", HouseId = 123 });
        AddScreenerSnapshot(db, 1, May(8),
            [Listing(1, 100, 1), Listing(1, 120, 2), Listing(2, 100, 1), Listing(3, 100, 1),
                Listing(6, 100, 1), Listing(7, 100, 1), Listing(9, 100, 1)]);
        AddScreenerSnapshot(db, 2, May(8, 1), [Listing(1, 100, 1)]);
        AddScreenerSnapshot(db, 3, May(8), [Listing(4, 100, 1)], houseId: 124);
        AddScreenerSnapshot(db, 4, May(8), [Listing(1, 100, 1), Listing(8, 100, 1)], region: "us");
        await db.SaveChangesAsync();

        using var scope = app.Services.CreateScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IItemLookupService>();
        Assert.Equal([1, 2, 3], (await lookup.SearchAsync("eu", 123)).Select(item => item.ItemId));
        Assert.Equal([1, 3], (await lookup.SearchAsync("eu", 123, "tOILE %_")).Select(item => item.ItemId));
        Assert.Equal([1, 2], (await lookup.SearchAsync("eu", 123, classId: 7)).Select(item => item.ItemId));
        Assert.Equal([new ItemLookupMatch(1, "Étoile %_ Dust", 7, 9, "COMMON", 0)],
            await lookup.SearchAsync("eu", 123, "éTOILE %_", classId: 7, subclassId: 9));
        Assert.Equal([3], (await lookup.SearchAsync("eu", 123, classId: 8, subclassId: 9)).Select(item => item.ItemId));
        await Assert.ThrowsAsync<ArgumentException>("subclassId", () => lookup.SearchAsync("eu", 123, subclassId: 9));
        Assert.Empty(await lookup.SearchAsync("eu", 123, "missing"));
        Assert.Empty(await lookup.SearchAsync("eu", 123, "bar", classId: 7));
        Assert.Empty(await lookup.SearchAsync("eu", 999));
        Assert.Equal("US Dust", Assert.Single(await lookup.SearchAsync("us", 123)).Name);
    }

    [Fact]
    public async Task ReturnsLatestEligiblePriceSupplyAndAnItemSpecificScreener()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);

        db.AuctionHouses.AddRange(
            new AuctionHouse { Region = "eu", HouseId = 123 },
            new AuctionHouse { Region = "eu", HouseId = 124 },
            new AuctionHouse { Region = "us", HouseId = 123 });
        AddScreenerSnapshot(db, 1, May(1, 23), [Listing(1, 1, 100)]);
        AddScreenerSnapshot(db, 2, May(2), [Listing(1, 100, 5), Listing(99, 99, 1)]);
        AddScreenerSnapshot(db, 3, May(6), [Listing(2, 75, 4)]);
        AddScreenerSnapshot(db, 4, May(8, 13), [Listing(1, 120, 2)], upstreamUtc: May(8, 11));
        AddScreenerSnapshot(db, 5, May(8, 12),
            [Listing(1, 120, 80), Listing(1, 125, 20), Listing(1, 0, 900), Listing(1, 110, 0)],
            upstreamUtc: May(8, 11));
        await db.SaveChangesAsync();

        using var scope = app.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var initial = Assert.IsType<ItemStats>(await analytics.GetItemStatsAsync("eu", 123, 1, default));
        Assert.Equal((1, 120m, 100m), (initial.ItemId, initial.MinimumUnitPriceCopper, initial.TotalUnitsAvailable));
        Assert.Equal((May(2), May(9), 100L, 120L, 20m), Summary(initial.Screener));

        AddScreenerSnapshot(db, 6, May(9), [Listing(1, 900, 0), Listing(1, 0, 900), Listing(3, 10, -1)]);
        AddScreenerSnapshot(db, 7, May(10), []);
        AddScreenerSnapshot(db, 8, May(10), [Listing(1, 300, 1), Listing(4, 100, 1)], houseId: 124);
        AddScreenerSnapshot(db, 9, May(10), [Listing(1, 400, 1), Listing(5, 100, 1)], region: "us");
        await db.SaveChangesAsync();

        var batch = await analytics.GetItemStatsAsync("eu", 123, [1, 2, 3, 4, 5, 6, 1], default);
        Assert.Equal([1, 2], batch.Select(item => item.ItemId));
        var latest = batch[0];
        Assert.Equal((initial.MinimumUnitPriceCopper, initial.TotalUnitsAvailable),
            (latest.MinimumUnitPriceCopper, latest.TotalUnitsAvailable));
        Assert.Equal(initial.Screener.Id, latest.Screener.Id);
        Assert.Equal(Summary(initial.Screener), Summary(latest.Screener));
        Assert.Equal((75m, 4m), (batch[1].MinimumUnitPriceCopper, batch[1].TotalUnitsAvailable));
        Assert.Equal((May(7).AddDays(-7), May(7), 75L, 75L, 0m), Summary(batch[1].Screener));
        Assert.Null(await analytics.GetItemStatsAsync("eu", 123, 3, default));
        Assert.Empty(await analytics.GetItemStatsAsync("eu", 123, [], default));
        Assert.Equal(2, await db.ScreenerSlotStatCache.CountAsync());
        Assert.Empty(await db.ItemTimeSlotStatCache.ToListAsync());
    }

    [Fact]
    public async Task ReturnsRoundedScreenerExtremaAndUnroundedSpreadOnFirstRequestAndCacheHit()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);

        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        AddScreenerSnapshot(db, 1, May(8, 10), [Listing(1, 1, 3)]);
        AddScreenerSnapshot(db, 2, May(8, 10).AddMinutes(30), [Listing(1, 2, 1)]);
        AddScreenerSnapshot(db, 3, May(8, 11), [Listing(1, 2, 1)]);
        AddScreenerSnapshot(db, 4, May(8, 11).AddMinutes(30), [Listing(1, 3, 1)]);
        await db.SaveChangesAsync();

        using var scope = app.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var first = Assert.Single(await analytics.GetItemStatsAsync("eu", 123, [1], default));
        var hit = Assert.IsType<ItemStats>(await analytics.GetItemStatsAsync("eu", 123, 1, default));
        var stored = await db.ScreenerSlotStatCache.AsNoTracking().SingleAsync();
        var direct = await analytics.GetScreenerAsync("eu", 123, 1, TimeSpan.FromDays(7), default);

        Assert.Equal((May(2), May(9), 2L, 3L, 100m), Summary(first.Screener));
        Assert.Equal(Summary(first.Screener), Summary(hit.Screener));
        Assert.Equal(Summary(first.Screener), Summary(stored));
        Assert.Equal(stored.Id, first.Screener.Id);
        Assert.Equal(stored.Id, hit.Screener.Id);
        Assert.Equal(stored.Id, direct?.Id);
    }

    private static BattleNetItem CatalogItem(int id, string name, int classId, int subclassId,
        string region = "eu", string locale = "en_GB") => new()
    {
        Namespace = $"static-forever-{region}", Locale = locale, ItemId = id, Name = name,
        ClassId = classId, SubclassId = subclassId, Quality = "COMMON", DownloadedUtc = May(8)
    };

    private static CommodityObservation Listing(int itemId, long price, long quantity) =>
        new() { ItemId = itemId, UnitPriceCopper = price, Quantity = quantity };

    private static void AddScreenerSnapshot(AppDbContext db, long id, DateTime downloadedUtc,
        List<CommodityObservation> observations, string region = "eu", int houseId = 123, DateTime? upstreamUtc = null,
        string houseName = "Auction House") =>
        db.CommoditySnapshots.Add(new CommoditySnapshot
        {
            Id = id, Region = region, HouseId = houseId, Ruleset = 15, HouseName = houseName,
            DownloadedUtc = downloadedUtc, UpstreamSnapshotUtc = upstreamUtc, Observations = observations
        });
}
