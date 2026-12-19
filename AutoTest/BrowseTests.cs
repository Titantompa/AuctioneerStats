using System.Data.Common;
using System.Net;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using WoWAHStats.Services;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task BrowseScopesCategoriesAndPoolsSevenDaysThroughTheCurrentHour()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedBrowseAsync(db);
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        app.Clock.SetUtcNow(May(8, 14).AddMinutes(21));
        using var client = app.CreateHttpsClient();
        using var anonymous = await client.GetAsync("/browse");
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.StartsWith("/sign-in", anonymous.Headers.Location!.OriginalString);
        await app.SeedSessionAsync(client);

        var page = await client.GetStringAsync("/browse");
        Assert.Contains("href=\"/browse\"", page);
        Assert.Contains("Select a subclass to see its items.", page);
        Assert.DoesNotContain("7-day quantity-weighted P5", page);
        Assert.Empty(await db.ScreenerSlotStatCache.ToListAsync());

        await using var scope = app.Services.CreateAsyncScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IItemLookupService>();
        var tree = await lookup.GetCategoryTreeAsync("eu", 123, default);
        Assert.Equal(["Class 8", "Trade Goods"], tree.Select(category => category.Label));
        var herbs = Assert.Single(tree[1].Subclasses);
        Assert.Equal("Herbs", herbs.Label);
        Assert.Equal(64, herbs.ItemCount);
        Assert.True(herbs.RequiresRangeSelection);
        Assert.Equal([("A–C", 30), ("D", 1), ("H", 32), ("W", 1)],
            herbs.Ranges.Select(range => (range.Label, range.Items.Count)));
        Assert.Equal(Enumerable.Range(1, 30), herbs.Ranges[0].Items.Select(item => item.ItemId));
        Assert.Equal(64, Assert.Single(herbs.Ranges[1].Items).ItemId);
        Assert.Equal(Enumerable.Range(31, 32), herbs.Ranges[2].Items.Select(item => item.ItemId));
        Assert.Equal("herb 31", herbs.Ranges[2].Items[0].Name);
        Assert.Equal(63, Assert.Single(herbs.Ranges[3].Items).ItemId);
        var other = Assert.Single(tree[0].Subclasses);
        Assert.Equal((9, "Subclass 9", 1), (other.SubclassId, other.Label, other.ItemCount));
        Assert.False(other.RequiresRangeSelection);
        Assert.Equal(102, Assert.Single(Assert.Single(other.Ranges).Items).ItemId);
        Assert.Equal("US Herb", Assert.Single(Assert.Single(Assert.Single(
            await lookup.GetCategoryTreeAsync("us", 123, default)).Subclasses).Ranges[0].Items).Name);
        var horde = Assert.Single(Assert.Single(await lookup.GetCategoryTreeAsync("eu", 113, default)).Subclasses);
        Assert.True(horde.RequiresRangeSelection);
        var hordeRange = Assert.Single(horde.Ranges);
        Assert.Equal("H", hordeRange.Label);
        Assert.Equal(32, hordeRange.Items.Count);
        Assert.Equal("Horde Herb", hordeRange.Items[^1].Name);

        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var stats = await analytics.GetCategoryItemStatsAsync("eu", 123, [1, 2, 3, 4, 5, 1], default);
        Assert.Equal(4, stats.Count);
        Assert.Equal(30, stats[1].QuantityWeightedP5Copper);
        Assert.Null(stats[2].QuantityWeightedP5Copper);
        Assert.Equal(60, stats[3].QuantityWeightedP5Copper);
        Assert.Equal(80, stats[4].QuantityWeightedP5Copper);
        var dashboard = await analytics.GetItemStatsAsync("eu", 123, 1, default);
        Assert.Equal(dashboard!.Screener.SpreadPercentage, stats[1].SpreadPercentage);
        Assert.True(stats[1].SpreadPercentage >= 15);
        app.Clock.SetUtcNow(May(8, 15));
        var nextHour = await analytics.GetCategoryItemStatsAsync("eu", 123, [1, 3], default);
        Assert.Equal(1, nextHour[1].QuantityWeightedP5Copper);
        Assert.Null(nextHour[3].QuantityWeightedP5Copper);
    }

    [BrowserFact]
    public async Task BrowserBrowseLoadsOnlySelectedRangesAndDiscardsCanceledResults()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedBrowseAsync(db);
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        var pendingQuery = Path.Combine(_storage.FullName, "browse-query-pending");
        var gate = new BrowseQueryGate(pendingQuery);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider)
        {
            DbInterceptors = [gate]
        };
        app.Clock.SetUtcNow(May(8, 14).AddMinutes(21));
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await app.SeedSessionAsync(client);
        await RunBrowserCheckAsync(client, "browse.cjs", [pendingQuery]);

        Assert.True(gate.Canceled);
        Assert.Equal(4, gate.Reads);
        var cacheIds = await db.ScreenerSlotStatCache.OrderBy(row => row.ItemId).Select(row => row.ItemId).ToArrayAsync();
        Assert.Equal(Enumerable.Range(1, 62).Where(id => id != 5), cacheIds);
    }

    private static async Task SeedBrowseAsync(AppDbContext db)
    {
        db.AuctionHouses.AddRange(new AuctionHouse { Region = "eu", HouseId = 123 },
            new AuctionHouse { Region = "eu", HouseId = 113 }, new AuctionHouse { Region = "us", HouseId = 123 });
        var tradeGoods = new BattleNetItemClass
        {
            Namespace = "static-forever-eu", Locale = "en_GB", ClassId = 7, Name = "Trade Goods", DownloadedUtc = May(8)
        };
        tradeGoods.Subclasses.Add(new BattleNetItemSubclass { SubclassId = 9, Name = "Herbs" });
        db.BattleNetItemClasses.Add(tradeGoods);
        foreach (var id in Enumerable.Range(1, 64).Reverse())
        {
            var prefix = id switch
            {
                <= 10 => "Aster",
                <= 20 => "Bloom",
                <= 30 => "Clover",
                31 => "herb",
                <= 62 => "Herb",
                63 => "Willow",
                _ => "Daisy"
            };
            db.BattleNetItems.Add(CatalogItem(id, $"{prefix} {id:00}", 7, 9));
        }
        db.BattleNetItems.AddRange(CatalogItem(102, "Old Cloth", 8, 9), CatalogItem(103, "Wrong Locale", 7, 9, locale: "fr_FR"),
            CatalogItem(104, "Catalog Only", 7, 9), CatalogItem(1, "US Herb", 7, 9, region: "us"),
            CatalogItem(106, "Horde Herb", 7, 9));
        AddScreenerSnapshot(db, 1, May(1, 14).AddMinutes(59), [Listing(1, 2, 1000), Listing(2, 50, 1), Listing(102, 200, 1)]);
        AddScreenerSnapshot(db, 2, May(1, 16), [Listing(1, 10, 1), Listing(3, 60, 1)], upstreamUtc: May(1, 15));
        AddScreenerSnapshot(db, 3, May(2, 2), [Listing(1, 20, 1)]);
        AddScreenerSnapshot(db, 4, May(8, 14).AddMinutes(10),
            [Listing(1, 30, 100), Listing(4, 80, 1), Listing(5, 0, 100), Listing(5, 90, 0), Listing(103, 300, 1), Listing(105, 300, 1),
                .. Enumerable.Range(6, 59).Select(id => Listing(id, id, 100))], houseName: "Alliance");
        AddScreenerSnapshot(db, 5, May(8, 16), [Listing(1, 1, 1000)], upstreamUtc: May(8, 15), houseName: "Alliance");
        AddScreenerSnapshot(db, 6, May(8, 13), [Listing(1, 400, 1000)], region: "us", houseName: "Horde");
        AddScreenerSnapshot(db, 7, May(8, 13), [Listing(106, 400, 1000), .. Enumerable.Range(31, 31).Select(id => Listing(id, id, 100))],
            houseId: 113, houseName: "Horde");
        await db.SaveChangesAsync();
    }

    private sealed class BrowseQueryGate(string pendingQuery) : DbCommandInterceptor
    {
        private int _reads;
        public int Reads => _reads;
        public bool Canceled { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("ef_sum", StringComparison.OrdinalIgnoreCase))
                return result;

            var read = Interlocked.Increment(ref _reads);
            if (read == 1)
            {
                try
                {
                    await File.WriteAllTextAsync(pendingQuery, "", cancellationToken);
                    await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    Canceled = true;
                    throw;
                }
            }
            if (read == 2)
                throw new InvalidOperationException("Synthetic browse statistics failure");

            return result;
        }
    }
}
