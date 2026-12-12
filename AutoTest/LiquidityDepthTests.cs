using System.Text.RegularExpressions;
using AutoTest.Utils;
using Core.Data.Entities;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoWAHStats.Services;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task DepthUsesTheLatestEligibleSnapshotForTheSelectedMarket()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        db.BattleNetItems.AddRange(CatalogItem(1, "Dust", 7, 9), CatalogItem(2, "Herb", 7, 9));
        db.AuctionHouses.AddRange(new AuctionHouse { Region = "eu", HouseId = 123 },
            new AuctionHouse { Region = "eu", HouseId = 124 }, new AuctionHouse { Region = "us", HouseId = 123 });
        AddScreenerSnapshot(db, 1, May(2), [Listing(1, 5, 10)]);
        AddScreenerSnapshot(db, 2, May(3), [Listing(1, 20, 2), Listing(1, 10, 3), Listing(1, 0, 20),
            Listing(2, 1, 0), Listing(3, 5, 10)], upstreamUtc: May(2));
        AddScreenerSnapshot(db, 3, May(4), [Listing(1, 100, 1)], upstreamUtc: May(1));
        AddScreenerSnapshot(db, 4, May(5), [Listing(1, 0, 1), Listing(1, 20, -1)]);
        AddScreenerSnapshot(db, 5, May(6), [Listing(3, 40, 4)]);
        AddScreenerSnapshot(db, 6, May(7), [Listing(1, 1, 1)], houseId: 124);
        AddScreenerSnapshot(db, 7, May(8), [Listing(1, 2, 2)], region: "us");
        await db.SaveChangesAsync();

        using var scope = app.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var depth = await analytics.GetLiquidityDepthAsync("eu", 123, 1, default);
        Assert.Equal([new LiquidityLevel(10, 10, 3, 3, 30, 60), new LiquidityLevel(20, 20, 2, 5, 70, 100)], depth);
        Assert.Empty(await analytics.GetLiquidityDepthAsync("eu", 123, 2, default));
        Assert.Contains("No eligible listings", await client.GetStringAsync("/item/2"));

        var html = await client.GetStringAsync("/item/1?region=eu&houseId=123");
        Assert.DoesNotContain("Stacks", html);
        Assert.Collection(DepthRows(html),
            row => AssertDepthRow(row, "10c", "3", "60%", "3", "30c"),
            row => AssertDepthRow(row, "20c", "2", "40%", "5", "70c"));
    }

    [Fact]
    public async Task MaximumOfOneShowsOneRangeAtOriginalCost()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider) { MaxLevels = 1 };
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        db.BattleNetItems.Add(CatalogItem(1, "Dust", 7, 9));
        AddScreenerSnapshot(db, 1, May(2), [Listing(1, 10, 3), Listing(1, 20, 2)]);
        await db.SaveChangesAsync();

        var html = await client.GetStringAsync("/item/1");
        AssertDepthRow(Assert.Single(DepthRows(html)), "10c–20c", "5", "100%", "5", "70c");
    }

    private static IEnumerable<string> DepthRows(string html)
    {
        var body = html.Split("<tbody")[1].Split("</tbody>")[0];
        return Regex.Matches(body.ReplaceLineEndings(""), "<tr[^>]*>(.*?)</tr>").Select(m => m.Groups[1].Value);
    }

    private static void AssertDepthRow(string row, string price, string units, string width, string cumulative, string cost)
    {
        var cells = Regex.Matches(row, "<t[hd][^>]*>(.*?)</t[hd]>").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal([price, units, cumulative, cost], cells.Select(cell => Regex.Replace(cell, @"<[^>]+>|\s+", "")));
        Assert.Contains("class=\"depth-track\"", cells[1]);
        Assert.Contains($"style=\"width: {width}\"", cells[1]);
    }

    [Fact]
    public async Task NonpositiveMaximumFailsStartup()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider) { MaxLevels = 0 };
        Assert.Throws<OptionsValidationException>(() => app.CreateHttpsClient());
    }

    [Fact]
    public void CompactionStartsAboveTwentyFivePrices()
    {
        var prices = Enumerable.Range(1, 26).Select(i => Listing(1, i, 1)).ToArray();
        var exact = CommodityStatistics.CalculateLiquidityDepth(prices.Take(25), 25);
        Assert.Equal(25, exact.Count);
        Assert.All(exact, level => Assert.Equal(1, level.UnitsAtLevel));
        var compact = CommodityStatistics.CalculateLiquidityDepth(prices.Reverse(), 25);
        Assert.Equal(22, compact.Count);
        Assert.Equal((1L, 3L), (compact[0].LowestUnitPrice, compact[0].UnitPrice));
        Assert.Equal((24L, 26L), (compact[^1].LowestUnitPrice, compact[^1].UnitPrice));
        Assert.Equal(compact.OrderBy(l => l.UnitPrice), compact);
        Assert.Equal((26m, 351m), (compact[^1].CumulativeUnits, compact[^1].CumulativeCostCopper));
    }

    [Fact]
    public void WeightedBoundsFoldOutliersAndPutBoundaryPricesInTheHigherBracket()
    {
        var depth = CommodityStatistics.CalculateLiquidityDepth([
            Listing(1, 1, 1), Listing(1, 10, 10), Listing(1, 20, 1), Listing(1, 30, 1),
            Listing(1, 40, 1), Listing(1, 50, 1), Listing(1, 60, 1), Listing(1, 70, 10), Listing(1, 100, 1)], 4);
        Assert.Equal([(1L, 20L, 12m), (30L, 30L, 1m), (40L, 40L, 1m), (50L, 100L, 13m)],
            depth.Select(l => (l.LowestUnitPrice, l.UnitPrice, l.UnitsAtLevel)));
        Assert.Equal((27m, 1101m), (depth[^1].CumulativeUnits, depth[^1].CumulativeCostCopper));
    }

    [Theory]
    [InlineData(1, 1, 1)] // Bounds meet.
    [InlineData(1, 100, 1)] // Bounds cross.
    [InlineData(100, 1, 1)] // No price below P95.
    [InlineData(1, 1, 100)] // No price above P5.
    public void InvalidBoundsFallBackToTheFullPriceRange(int low, int mid, int high)
    {
        var depth = CommodityStatistics.CalculateLiquidityDepth([
            Listing(1, 10, low), Listing(1, 20, mid), Listing(1, 30, high)], 2);
        Assert.Equal([(10L, 10L), (20L, 30L)], depth.Select(l => (l.LowestUnitPrice, l.UnitPrice)));
    }
}
