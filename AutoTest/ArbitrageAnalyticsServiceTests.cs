using System.Data.Common;
using System.Text;
using AuctioneerStats.Components.Pages;
using AuctioneerStats.Data;
using AuctioneerStats.Services;
using AuctioneerStats.Services.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using InMemoryAuctionApp = AutoTest.AuctionPageHttpTests.InMemoryAuctionApp;

namespace AutoTest;

public sealed class ArbitrageAnalyticsServiceTests
{
    private const int ItemId = 100;
    private static readonly TimeSpan SevenDays = TimeSpan.FromDays(7);
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task BrowserIntervalsKeepRepeatedHoursAndReuseOnlyExactUtcCacheKeys()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        var startUtc = new DateTime(2025, 10, 26, 0, 0, 0, DateTimeKind.Utc);
        await ImportAsync(importer, startUtc, 10);
        await ImportAsync(importer, startUtc.AddHours(1), 20);
        var factionId = await AllianceIdAsync(db);
        var history = await analytics.GetItemSnapshotHistoryAsync(factionId, ItemId, startUtc.AddDays(1));
        Assert.NotNull(history);

        Task<IReadOnlyList<LocalAuctionHour>> LoadAsync(string zoneId, HistoryLookback lookback, HistoryDayMode dayMode) =>
            LocalAuctionHistory.LoadAsync(analytics, factionId, ItemId, history, TimeZoneInfo.FindSystemTimeZoneById(zoneId),
                lookback, dayMode);

        var stockholm = await LoadAsync("Europe/Stockholm", HistoryLookback.All, HistoryDayMode.Compare);
        var repeatedHour = stockholm.Single(hour => hour.DayGroup == HistoryDayGroup.Weekend && hour.Hour == 2);
        Assert.Collection(repeatedHour.Slots,
            slot =>
            {
                Assert.Equal(new UtcStatisticsSlot(startUtc, startUtc.AddHours(1)), slot.UtcBounds);
                Assert.Equal(1, slot.Statistics?.SnapshotCount);
                Assert.Equal(10, slot.Statistics?.MinUnitPrice);
            },
            slot =>
            {
                Assert.Equal(new UtcStatisticsSlot(startUtc.AddHours(1), startUtc.AddHours(2)), slot.UtcBounds);
                Assert.Equal(1, slot.Statistics?.SnapshotCount);
                Assert.Equal(20, slot.Statistics?.MinUnitPrice);
            });
        Assert.Null(Assert.Single(stockholm.Single(hour => hour.DayGroup == HistoryDayGroup.Weekend && hour.Hour == 3)
            .Slots).Statistics);
        await AssertCacheCountsAsync(db, slots: 2, summaries: 0);

        var kolkata = await LoadAsync("Asia/Kolkata", HistoryLookback.ThirtyDays, HistoryDayMode.Weekends);
        Assert.Contains(kolkata.Single(hour => hour.Hour == 5).Slots, slot =>
            slot.UtcBounds.StartUtc == startUtc.AddMinutes(-30) && slot.Statistics?.SnapshotCount == 1);
        await AssertCacheCountsAsync(db, slots: 4, summaries: 0);

        var weekdays = await LoadAsync("Europe/Paris", HistoryLookback.SevenDays, HistoryDayMode.Weekdays);
        Assert.All(weekdays.SelectMany(hour => hour.Slots), slot => Assert.Null(slot.Statistics));
        var paris = await LoadAsync("Europe/Paris", HistoryLookback.SevenDays, HistoryDayMode.AllDays);
        Assert.Equal(repeatedHour.Slots.Select(slot => slot.Statistics),
            paris.Single(hour => hour.Hour == 2).Slots.Where(slot => slot.Statistics is not null)
                .Select(slot => slot.Statistics));
        await AssertCacheCountsAsync(db, slots: 4, summaries: 0);
    }

    [Fact]
    public async Task LiquidityUsesLatestEligibleItemAndFactionSnapshot()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        await ImportAsync(importer, Utc(1), 200);
        await ImportAsync(importer, Utc(2), 300);
        await ImportListingsAsync(importer, Utc(2), "_Alliance", [(ItemId, 10, 1), (ItemId, 20, 2), (ItemId, 40, 2)]);
        await ImportAsync(importer, Utc(3), 400, quantity: 0);
        await ImportAsync(importer, Utc(4), 500, itemId: ItemId + 1);
        await ImportAsync(importer, Utc(5), 600, faction: "_Horde");
        await ImportAsync(importer, Utc(6), -1, itemId: ItemId + 2);

        var alliance = await AllianceIdAsync(db);
        Assert.Equal(
            [new LiquidityDepthLevel(10, 10, 2, 3, 3, 30, 60), new LiquidityDepthLevel(20, 20, 1, 2, 5, 70, 100)],
            await analytics.GetLiquidityDepthAsync(alliance, ItemId));
        Assert.Empty(await analytics.GetLiquidityDepthAsync(alliance, ItemId + 2));
    }

    [Fact]
    public async Task LiquidityKeepsFractionalPricesAndOriginalBuyoutCosts()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        await ImportListingsAsync(importer, Utc(1), "_Alliance", [(ItemId, 4, 3), (ItemId, 5, 3)]);

        var levels = await analytics.GetLiquidityDepthAsync(await AllianceIdAsync(db), ItemId);
        Assert.Equal(
            [new LiquidityDepthLevel(4m / 3m, 4m / 3m, 1, 3, 3, 4, 50),
             new LiquidityDepthLevel(5m / 3m, 5m / 3m, 1, 3, 6, 9, 100)], levels);
    }

    [Fact]
    public async Task LiquidityUsesEqualPriceBracketsAboveTwentyFiveDistinctPrices()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        var prices = Enumerable.Range(1, 23).Concat([27, 28, 30]);
        var stacks = prices.Select(price =>
        {
            var quantity = price is 2 or 30 ? 20 : 1;
            return (ItemId, Buyout: (long)price * quantity, Quantity: quantity);
        }).ToArray();
        await ImportListingsAsync(importer, Utc(1), "_Alliance", stacks[..25]);
        var alliance = await AllianceIdAsync(db);
        var exact = await analytics.GetLiquidityDepthAsync(alliance, ItemId);
        Assert.Equal(25, exact.Count);
        Assert.All(exact, level => Assert.Equal(level.UnitPrice, level.LowestUnitPrice));

        await ImportListingsAsync(importer, Utc(2), "_Alliance", stacks);
        var compacted = await analytics.GetLiquidityDepthAsync(alliance, ItemId);
        // Weighted P5 and P95 are 2 and 30. The inner bounds are 3 and 28, yielding 1-copper brackets.
        Assert.Equal(new[] { 3m }.Concat(Enumerable.Range(4, 20).Select(price => (decimal)price)).Append(30m),
            compacted.Select(level => level.UnitPrice));
        Assert.Equal(1, compacted[0].LowestUnitPrice);
        Assert.Equal(27, compacted[^1].LowestUnitPrice);
        Assert.Equal(3, compacted[0].AuctionCount);
        Assert.Equal(3, compacted[^1].AuctionCount);
        Assert.Equal(stacks.Length, compacted.Sum(level => level.AuctionCount));
        Assert.Equal(stacks.Sum(stack => stack.Quantity), compacted[^1].CumulativeUnits);
        Assert.Equal(stacks.Sum(stack => stack.Buyout), compacted[^1].CumulativeCostCopper);
        Assert.Equal(100, compacted[^1].PercentOfTotalSupply);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(26, false)]
    [InlineData(13, false)]
    [InlineData(13, true)]
    public async Task LiquidityFallsBackToFullPriceRangeWhenInnerBoundsAreUnusable(int peak, bool addShoulders)
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        var stacks = Enumerable.Range(1, 26).Select(price =>
        {
            var quantity = price == peak ? 1_000 : addShoulders && Math.Abs(price - peak) == 1 ? 100 : 1;
            return (ItemId, Buyout: (long)price * quantity, Quantity: quantity);
        }).ToArray();
        await ImportListingsAsync(importer, Utc(1), "_Alliance", stacks);

        var levels = await analytics.GetLiquidityDepthAsync(await AllianceIdAsync(db), ItemId);
        Assert.Equal(25, levels.Count);
        Assert.Equal(1, levels[0].UnitPrice);
        Assert.Equal(25, levels[^1].LowestUnitPrice);
        Assert.Equal(26, levels[^1].UnitPrice);
        Assert.Equal(stacks.Sum(stack => stack.Buyout), levels[^1].CumulativeCostCopper);
    }

    [Fact]
    public async Task ItemStatsUseLatestEligibleItemSnapshotAndSevenDaySummary()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        await ImportAsync(importer, Utc(2).AddSeconds(-1), buyout: 10);
        await ImportAsync(importer, Utc(2), buyout: 100);
        await ImportListingsAsync(importer, Utc(8, 12), "_Alliance",
            [(ItemId, 480, 4), (ItemId, 450, 3), (ItemId, 1, 0)]);
        await ImportAsync(importer, Utc(9), buyout: 1, quantity: 0);
        await ImportAsync(importer, Utc(10), buyout: 200, itemId: ItemId + 2);
        await ImportAsync(importer, Utc(10), buyout: 10, itemId: ItemId + 1, faction: "_Horde");
        await ImportAsync(importer, Utc(10), buyout: 1, quantity: 0, itemId: ItemId + 3);
        var faction = await AllianceIdAsync(db);

        Assert.Empty(await analytics.GetItemStatsAsync(faction, []));
        Assert.Null(await analytics.GetItemStatsAsync(faction, ItemId + 1));
        await AssertCacheCountsAsync(db, slots: 0, summaries: 0);

        var batch = await analytics.GetItemStatsAsync(faction, [ItemId + 1, ItemId, ItemId + 2, ItemId, ItemId + 3]);
        var expected = new AuctionItemStatistics(ItemId, 120, 7,
            new ScreenerSummary(new UtcStatisticsSlot(Utc(2), Utc(9)), 100, 120, 20));
        Assert.Collection(batch,
            item => Assert.Equal(expected, item),
            item => Assert.Equal(new AuctionItemStatistics(ItemId + 2, 200, 1,
                new ScreenerSummary(new UtcStatisticsSlot(Utc(4), Utc(11)), 200, 200, 0)), item));
        Assert.Equal(expected, await analytics.GetItemStatsAsync(faction, ItemId));
        Assert.Equal(expected.ScreenerSummary, await analytics.GetScreenerSummaryAsync(faction, ItemId, SevenDays));
        await AssertCacheCountsAsync(db, slots: 0, summaries: 2);
    }

    [Fact]
    public async Task ItemStatsAcceptCatalogSizedBatches()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        const int catalogSize = 33_000;
        await ImportAsync(importer, Utc(8), buyout: 120, itemId: catalogSize);
        var faction = await AllianceIdAsync(db);

        var itemIds = Enumerable.Range(1, catalogSize).ToArray();
        var expected = new AuctionItemStatistics(catalogSize, 120, 1,
            new ScreenerSummary(new UtcStatisticsSlot(Utc(2), Utc(9)), 120, 120, 0));
        Assert.Equal(expected, Assert.Single(await analytics.GetItemStatsAsync(faction, itemIds)));
        Assert.Equal(expected, Assert.Single(await analytics.GetItemStatsAsync(faction, itemIds)));
        await AssertCacheCountsAsync(db, slots: 0, summaries: 1);
    }

    [Fact]
    public async Task ItemStatsKeepFractionalMinimumAndReuseRoundedExtremaWithUnroundedSpread()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        await ImportAsync(importer, Utc(7, 12), buyout: 1, quantity: 4);
        await ImportAsync(importer, Utc(8, 12), buyout: 2, quantity: 4);
        var faction = await AllianceIdAsync(db);
        var expected = new AuctionItemStatistics(ItemId, 0.50m, 4,
            new ScreenerSummary(new UtcStatisticsSlot(Utc(2), Utc(9)), 1, 1, 100m));

        Assert.Equal(expected, await analytics.GetItemStatsAsync(faction, ItemId));
        var cached = await db.ScreenerSlotStatCaches.SingleAsync();
        Assert.Equal(1, cached.LowestHourlyP5UnitPrice);
        Assert.Equal(1, cached.HighestHourlyP5UnitPrice);
        Assert.Equal(100m, cached.SpreadPercentage);
        Assert.Equal(expected, Assert.Single(await analytics.GetItemStatsAsync(faction, [ItemId])));
        await AssertCacheCountsAsync(db, slots: 0, summaries: 1);
    }

    [Fact]
    public async Task ItemStatsSelectOneImportWhenScanTimesTie()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        var scanTime = Utc(8, 12);
        await ImportAsync(importer, scanTime, buyout: 30);
        await ImportAsync(importer, scanTime, buyout: 15, quantity: 3);
        var faction = await AllianceIdAsync(db);

        Assert.Equal(new AuctionItemStatistics(ItemId, 5, 3,
            new ScreenerSummary(new UtcStatisticsSlot(Utc(2), Utc(9)), 12, 12, 0)),
            await analytics.GetItemStatsAsync(faction, ItemId));
    }

    [Fact]
    public async Task MaterializesOnlyRequestedNonemptySlotsAndLookbacks()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        await AssertCacheCountsAsync(db, slots: 0, summaries: 0);

        var march = Utc(1, month: 3);
        var may2 = Utc(2);
        var latest = Utc(8, 12);
        await ImportAsync(importer, march, buyout: 10);
        await ImportAsync(importer, may2.AddSeconds(-1), buyout: 50);
        await ImportAsync(importer, may2, buyout: 100);
        await ImportAsync(importer, latest, buyout: 120);
        var faction = await AllianceIdAsync(db);
        await AssertCacheCountsAsync(db, slots: 0, summaries: 0);

        var hour = new UtcStatisticsSlot(latest, latest.AddHours(1));
        var hourly = Assert.IsType<AuctionSlotStatistics>(await analytics.GetSlotStatisticsAsync(faction, ItemId, hour));
        Assert.Equal(new AuctionSlotStatistics(hour, 120, 120, 120, 120, 1, 1), hourly);
        Assert.Null(await analytics.GetSlotStatisticsAsync(faction, ItemId, new UtcStatisticsSlot(Utc(7), Utc(7, 1))));
        Assert.Null(await analytics.GetScreenerSummaryAsync(faction, ItemId, new UtcStatisticsSlot(Utc(7), Utc(7, 1))));
        Assert.Null(await analytics.GetScreenerSummaryAsync(faction, ItemId + 1, SevenDays));
        await AssertCacheCountsAsync(db, slots: 1, summaries: 0);

        var week = Assert.IsType<ScreenerSummary>(await analytics.GetScreenerSummaryAsync(faction, ItemId, SevenDays));
        Assert.Equal(new ScreenerSummary(new UtcStatisticsSlot(may2, Utc(9)), 100, 120, 20), week);
        var month = new UtcStatisticsSlot(Utc(9).AddDays(-30), Utc(9));
        Assert.Equal(new ScreenerSummary(month, 50, 120, 140),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, TimeSpan.FromDays(30)));
        await AssertCacheCountsAsync(db, slots: 1, summaries: 2);

        var wholeWeek = Assert.IsType<AuctionSlotStatistics>(
            await analytics.GetSlotStatisticsAsync(faction, ItemId, week.Lookback));
        Assert.Equal(new AuctionSlotStatistics(week.Lookback, 110, 110, 110, 110, 2, 1), wholeWeek);
        Assert.Equal(wholeWeek, await analytics.GetSlotStatisticsAsync(faction, ItemId, week.Lookback));
        Assert.Equal(week, await analytics.GetScreenerSummaryAsync(faction, ItemId, week.Lookback));
        Assert.Equal(DateTimeKind.Utc, week.Lookback.EndUtc.Kind);
        await AssertCacheCountsAsync(db, slots: 2, summaries: 2);

        Assert.Equal(new ScreenerSummary(new UtcStatisticsSlot(march, latest), 10, 120, 1100),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, TimeSpan.Zero));
        await AssertCacheCountsAsync(db, slots: 2, summaries: 3);
    }

    [Fact]
    public async Task ScreenerUsesInclusiveBoundsAndUnroundedHourlyPrices()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        var start = Utc(7, 12);
        var anchor = Utc(8, 11, 20);
        var end = Utc(8, 12);
        var bounds = new UtcStatisticsSlot(start, end);

        await ImportAsync(importer, start.AddSeconds(-1), buyout: 1, quantity: 8);
        await ImportAsync(importer, start, buyout: 1, quantity: 4);
        var faction = await AllianceIdAsync(db);
        Assert.Equal(new ScreenerSummary(new UtcStatisticsSlot(start.AddSeconds(-1), start), 1, 1, 100),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, TimeSpan.Zero));
        await ImportAsync(importer, anchor, buyout: 2, quantity: 4);

        var day = new ScreenerSummary(bounds, 1, 1, 100);
        Assert.Equal(day, await analytics.GetScreenerSummaryAsync(faction, ItemId, TimeSpan.FromHours(24)));
        Assert.Equal(day, await analytics.GetScreenerSummaryAsync(faction, ItemId, bounds));
        Assert.Equal(new ScreenerSummary(new UtcStatisticsSlot(anchor.AddHours(-2), anchor), 1, 1, 0),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, TimeSpan.FromHours(2)));
        Assert.Equal(new AuctionSlotStatistics(bounds, 1, 1, 1, 1, 2, 4),
            await analytics.GetSlotStatisticsAsync(faction, ItemId, bounds));

        await ImportAsync(importer, end, buyout: 3, quantity: 4);
        await ImportAsync(importer, end.AddSeconds(1), buyout: 100);
        Assert.Equal(new ScreenerSummary(bounds, 1, 1, 200),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, bounds));
    }

    [Fact]
    public async Task ImportsPurgeAffectedCachesAndRetainValidEarlierBounds()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        var anchor = Utc(8, 12);
        var bounds = new UtcStatisticsSlot(Utc(2), Utc(9));
        await ImportAsync(importer, anchor, buyout: 100);
        var faction = await AllianceIdAsync(db);
        Assert.Equal(new ScreenerSummary(new UtcStatisticsSlot(anchor, anchor), 100, 100, 0),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, TimeSpan.Zero));
        await analytics.GetSlotStatisticsAsync(faction, ItemId, bounds);
        await analytics.GetScreenerSummaryAsync(faction, ItemId, SevenDays);
        var slotId = await db.ItemTimeSlotStatCaches.Select(row => row.Id).SingleAsync();
        var summaryId = await db.ScreenerSlotStatCaches.Where(row => row.EndUtc == bounds.EndUtc)
            .Select(row => row.Id).SingleAsync();

        await ImportAsync(importer, Utc(10), buyout: 1, itemId: ItemId + 1);
        await ImportAsync(importer, Utc(10), buyout: 1, faction: "_Horde");
        await ImportAsync(importer, Utc(4), buyout: 1, quantity: 0);
        Assert.True(await db.ItemTimeSlotStatCaches.AnyAsync(row => row.Id == slotId));
        Assert.True(await db.ScreenerSlotStatCaches.AnyAsync(row => row.Id == summaryId));
        Assert.Equal(bounds, (await analytics.GetScreenerSummaryAsync(faction, ItemId, SevenDays))?.Lookback);

        await ImportAsync(importer, Utc(4), buyout: 200);
        Assert.Empty(await db.ItemTimeSlotStatCaches.ToArrayAsync());
        Assert.False(await db.ScreenerSlotStatCaches.AnyAsync(row => row.EndUtc == bounds.EndUtc));
        Assert.Equal(new ScreenerSummary(bounds, 100, 200, 100),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, SevenDays));
        Assert.Equal(2, (await analytics.GetSlotStatisticsAsync(faction, ItemId, bounds))?.SnapshotCount);

        await ImportAsync(importer, anchor, buyout: 300);
        await AssertCacheCountsAsync(db, slots: 0, summaries: 0);
        Assert.Equal(new ScreenerSummary(bounds, 200, 200, 0),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, SevenDays));
        Assert.Equal(3, (await analytics.GetSlotStatisticsAsync(faction, ItemId, bounds))?.SnapshotCount);

        await ImportAsync(importer, bounds.EndUtc, buyout: 400);
        await AssertCacheCountsAsync(db, slots: 1, summaries: 0);
        Assert.Equal(3, (await analytics.GetSlotStatisticsAsync(faction, ItemId, bounds))?.SnapshotCount);
        Assert.Equal(new ScreenerSummary(bounds, 200, 400, 100),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, bounds));
        var advanced = new UtcStatisticsSlot(Utc(3), Utc(10));
        Assert.Equal(new ScreenerSummary(advanced, 200, 400, 100),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, SevenDays));

        await ImportAsync(importer, Utc(11), buyout: 500);
        await AssertCacheCountsAsync(db, slots: 1, summaries: 2);
        Assert.Equal(new ScreenerSummary(new UtcStatisticsSlot(Utc(5), Utc(12)), 200, 500, 150),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, SevenDays));
        Assert.Equal(new ScreenerSummary(advanced, 200, 400, 100),
            await analytics.GetScreenerSummaryAsync(faction, ItemId, advanced));
        await AssertCacheCountsAsync(db, slots: 1, summaries: 3);
    }

    [Fact]
    public async Task FailedPurgeRollsBackTheImportAndBothCaches()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        var bounds = new UtcStatisticsSlot(Utc(8), Utc(9));
        await ImportAsync(importer, Utc(8, 12), buyout: 100);
        var faction = await AllianceIdAsync(db);
        var slot = await analytics.GetSlotStatisticsAsync(faction, ItemId, bounds);
        var summary = await analytics.GetScreenerSummaryAsync(faction, ItemId, bounds);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectScreenerPurge BEFORE DELETE ON ScreenerSlotStatCaches
            BEGIN
                SELECT RAISE(ABORT, 'Test screener purge failed');
            END;
            """);

        var error = await Assert.ThrowsAsync<SqliteException>(() => ImportAsync(importer, Utc(8, 13), buyout: 200));
        Assert.Contains("Test screener purge failed", error.Message);
        Assert.Equal(1, await db.AuctionEntries.CountAsync());
        Assert.Equal(1, await db.ImportedFiles.CountAsync(file => !file.Succeeded));
        await AssertCacheCountsAsync(db, slots: 1, summaries: 1);
        Assert.Equal(slot, await analytics.GetSlotStatisticsAsync(faction, ItemId, bounds));
        Assert.Equal(summary, await analytics.GetScreenerSummaryAsync(faction, ItemId, bounds));
    }

    [Fact]
    public async Task ConcurrentCacheMissesDuringImportMaterializeOneFreshRowPerTable()
    {
        var transactions = new TransactionObserver(expectedTransactions: 4);
        await using var app = new InMemoryAuctionApp(transactions);
        await using var scope = app.Services.CreateAsyncScope();
        var (analytics, importer, database) = ResolveServices(scope);
        await using var db = database;
        var bounds = new UtcStatisticsSlot(Utc(8), Utc(9));
        await ImportAsync(importer, Utc(8, 12), buyout: 100);
        var faction = await AllianceIdAsync(db);
        var importsPaused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeImport = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var import = ImportAsync(importer, Utc(8, 13), buyout: 200, reportProgress: async progress =>
        {
            if (progress.Phase == ScanImportPhase.Importing && progress.Completed == 1)
            {
                importsPaused.SetResult();
                await resumeImport.Task.WaitAsync(TestTimeout);
            }
        });
        await importsPaused.Task.WaitAsync(TestTimeout);
        transactions.Arm();

        var slots = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            analytics.GetSlotStatisticsAsync(faction, ItemId, bounds))).ToArray();
        var summaries = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            analytics.GetScreenerSummaryAsync(faction, ItemId, bounds))).ToArray();
        try
        {
            await transactions.TransactionsStarting.WaitAsync(TestTimeout);
        }
        finally
        {
            resumeImport.SetResult();
        }

        await import.WaitAsync(TestTimeout);
        Assert.All(await Task.WhenAll(slots).WaitAsync(TestTimeout), result =>
            Assert.Equal(new AuctionSlotStatistics(bounds, 150, 150, 150, 150, 2, 1), result));
        Assert.All(await Task.WhenAll(summaries).WaitAsync(TestTimeout), result =>
            Assert.Equal(new ScreenerSummary(bounds, 100, 200, 100), result));
        await AssertCacheCountsAsync(db, slots: 1, summaries: 1);
    }

    private static (IArbitrageAnalyticsService Analytics, IScanImportService Importer, AppDbContext Database)
        ResolveServices(AsyncServiceScope scope) => (
            scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>(),
            scope.ServiceProvider.GetRequiredService<IScanImportService>(),
            scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext());

    private static Task ImportAsync(IScanImportService importer, DateTime scanTime, long buyout, int quantity = 1,
        int itemId = ItemId, string faction = "_Alliance", Func<ScanImportProgress, Task>? reportProgress = null) =>
        ImportListingsAsync(importer, scanTime, faction, [(itemId, buyout, quantity)], reportProgress);

    internal static async Task ImportListingsAsync(IScanImportService importer, DateTime scanTime, string faction,
        IReadOnlyList<(int ItemId, long Buyout, int Quantity)> listings, Func<ScanImportProgress, Task>? reportProgress = null)
    {
        var timestamp = new DateTimeOffset(scanTime).ToUnixTimeSeconds();
        var tuples = string.Join(',', listings.Select(listing => $$"""
            {"|Hitem:{{listing.ItemId}}:|h[Wool]|h",15,1,11,nil,1,4,{{timestamp}},"Wool",nil,{{listing.Quantity}},1,true,0,0,0,{{listing.Buyout}},0,false,nil,0,"",{{listing.ItemId}},0,0,0,0,}
            """));
        var lua = $$$"""
            AucScanData = { ["Version"] = 1.4, ["scans"] = {
                ["{{{faction}}}"] = { ["ropes"] = {
                    'return {{{{tuples}}},}'
                } }
            } }
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(lua));
        var result = await importer.ImportFileAsync(stream, "scan.lua", reportProgress: reportProgress);
        Assert.Equal(ImportStatus.Success, result.ImportStatus);
    }

    private static Task<int> AllianceIdAsync(AppDbContext db) =>
        db.Factions.Where(faction => faction.Name == "_Alliance").Select(faction => faction.Id).SingleAsync();

    private static DateTime Utc(int day, int hour = 0, int minute = 0, int month = 5) =>
        new(2026, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static async Task AssertCacheCountsAsync(AppDbContext db, int slots, int summaries)
    {
        Assert.Equal(slots, await db.ItemTimeSlotStatCaches.CountAsync());
        Assert.Equal(summaries, await db.ScreenerSlotStatCaches.CountAsync());
    }

    private sealed class TransactionObserver(int expectedTransactions) : DbTransactionInterceptor
    {
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int remaining;

        public Task TransactionsStarting => ready.Task;

        public void Arm() => Volatile.Write(ref remaining, expectedTransactions);

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Decrement(ref remaining) == 0)
            {
                ready.TrySetResult();
            }

            return ValueTask.FromResult(result);
        }
    }
}
