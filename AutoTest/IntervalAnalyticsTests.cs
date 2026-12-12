using System.Data.Common;
using AutoTest.Utils;
using Core.Data.Entities;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using WoWAHStats.Authentication;
using WoWAHStats.Components.Pages;
using WoWAHStats.Services;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task IntervalPreferencesArePrivateToEachSignIn()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        var sessions = app.Services.GetRequiredService<BattleNetSessions>();
        var now = app.Clock.GetUtcNow();
        var first = sessions.Create("same-user", "token", now.AddHours(1), now);
        sessions.SetIntervals(first, new(Lookback.SevenDays, DayMode.Compare));
        sessions.SetIntradayLayout(first, PlotLayout.Stacked);
        sessions.SetIntradayExplanation(first, true);
        var second = sessions.Create("same-user", "token", now.AddHours(1), now);
        Assert.Equal(new IntervalPreferences(Lookback.ThirtyDays, DayMode.All), sessions.GetIntervals(second));
        Assert.Equal(new IntervalPreferences(Lookback.SevenDays, DayMode.Compare), sessions.GetIntervals(first));
        Assert.Equal(new IntradayPreferences(PlotLayout.SideBySide, false), sessions.GetIntraday(second));
        Assert.Equal(new IntradayPreferences(PlotLayout.Stacked, true), sessions.GetIntraday(first));
    }

    [Fact]
    public async Task RepeatedLocalHourGroupsBothScansAndPreservesEmptySlots()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var scope = app.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        var boundary = new DateTime(2025, 10, 26, 1, 0, 0, DateTimeKind.Utc);
        AddAnalyticsSnapshot(db, boundary.AddTicks(-1), 100);
        AddAnalyticsSnapshot(db, boundary, 200);
        AddAnalyticsSnapshot(db, boundary.AddDays(1), 300);
        await db.SaveChangesAsync();

        var window = new LocalWindow(new(2025, 10, 26), new(2025, 10, 27));
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var groups = await window.GetGroupsAsync(zone, DayMode.Compare, analytics, new("eu", 123, "House"), 1, default);
        var weekend = groups[new(2, DayGroup.Weekend)].ToArray();
        Assert.Equal([100L, 200L], weekend.Select(s => s.Summary!.P5UnitPriceCopper));
        Assert.All(weekend, s => Assert.Equal(1, s.Summary!.SnapshotCount));
        Assert.Equal(300, Assert.Single(groups[new(2, DayGroup.Weekday)]).Summary!.P5UnitPriceCopper);
        Assert.Null(Assert.Single(groups[new(3, DayGroup.Weekend)]).Summary);

        var intraday = scope.ServiceProvider.GetRequiredService<IntradayChartData>();
        var chart = await intraday.LoadAsync(new("eu", 123, "House"), 1, window, zone, DayMode.Compare, default);
        var repeated = chart.Plots.Single(plot => plot.Days == DayGroup.Weekend).Hours[2];
        Assert.Equal((100m, 100m, 4m), (repeated.P5, repeated.Median, repeated.TotalAverage));
        Assert.Equal([2m, 2m], repeated.BandAverages.Where(average => average > 0));
    }

    [Fact]
    public async Task HistoryUsesHouseCoverageAndChecksFreshnessIndependently()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        app.Clock.SetUtcNow(May(11, 10));
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        await SeedDashboardAsync(db);
        db.AuctionHouses.Add(new AuctionHouse { Region = "us", HouseId = 123 });
        AddScreenerSnapshot(db, 10, May(1), []);
        AddScreenerSnapshot(db, 11, May(10), [], upstreamUtc: May(9));
        AddScreenerSnapshot(db, 12, May(11), [Listing(1, 120, 1)], region: "us");
        AddScreenerSnapshot(db, 13, May(12), [], houseId: 113);
        await db.SaveChangesAsync();

        using var scope = app.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var recent = await analytics.GetHistoryAsync("eu", 123, 1, May(11, 10), default);
        Assert.Equal(new ScanHistory(May(1), May(9), May(8, 10), true), recent);
        var page = await client.GetStringAsync("/item/1");
        Assert.Contains("UTC (fallback)", page);
        Assert.Contains("2026-04-09", page);
        Assert.Contains("2026-05-08", page);
        Assert.DoesNotContain("last three days", page);
        Assert.True(page.IndexOf("Hourly trends", StringComparison.Ordinal) <
                    page.IndexOf("Liquidity depth", StringComparison.Ordinal));

        app.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Contains("last three days", await client.GetStringAsync("/item/1"));
        var invalid = await client.GetStringAsync("/item/6");
        Assert.Contains("valid listing", invalid);
        Assert.Contains("2026-04-10", invalid);
        Assert.Contains("2026-05-09", invalid);
        var history = await analytics.GetHistoryAsync("eu", 123, 6, May(11), default);
        Assert.Equal(new LocalWindow(new(2026, 5, 3), new(2026, 5, 9)),
            LocalWindow.Resolve(history!, Lookback.SevenDays, TimeZoneInfo.Utc));
    }

    [Fact]
    public async Task MonthlyBatchReusesExactKeysAndKeepsEmptyHours()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        var counter = new CommandCounter();
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider)
        {
            DbInterceptors = [counter]
        };
        using var scope = app.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        for (var hour = 0; hour < 120; hour++)
            AddAnalyticsSnapshot(db, May(1).AddHours(hour), 100 + hour);
        await db.SaveChangesAsync();

        var window = new LocalWindow(new(2026, 5, 1), new(2026, 5, 30));
        var bounds = window.Slots(TimeZoneInfo.Utc, DayMode.All).Select(s => s.Bounds).ToArray();
        var first = await analytics.GetSlotAsync("eu", 123, 1, bounds[0], default);
        counter.Commands = 0;
        var batch = await analytics.GetSlotsAsync("eu", 123, 1, bounds, default);
        Assert.InRange(counter.Commands, 1, 7);
        Assert.Equal(720, batch.Count);
        Assert.Equal(first!.Id, batch[bounds[0]]!.Id);
        Assert.Equal(1, batch[bounds[0]]!.SnapshotCount);
        Assert.Equal(101, batch[bounds[1]]!.P5UnitPriceCopper);
        Assert.Null(batch[bounds[120]]);
        Assert.Equal(120, await db.ItemTimeSlotStatCache.CountAsync());

        var fractional = window.Slots(TimeZoneInfo.FindSystemTimeZoneById("Asia/Kathmandu"), DayMode.All)
            .Single(s => s.Bounds.StartUtc < May(1) && s.Bounds.EndUtc > May(1)).Bounds;
        var other = await analytics.GetSlotsAsync("eu", 123, 1, [fractional, bounds[0]], default);
        Assert.NotEqual(first.Id, other[fractional]!.Id);
        Assert.Equal(first.Id, other[bounds[0]]!.Id);
        var single = await analytics.GetSlotAsync("eu", 123, 1, bounds[1], default);
        Assert.Equal(batch[bounds[1]]!.Id, single!.Id);
        Assert.Equal(121, await db.ItemTimeSlotStatCache.CountAsync());
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Commands;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands++;
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Commands++;
            return ValueTask.FromResult(result);
        }
    }
}
