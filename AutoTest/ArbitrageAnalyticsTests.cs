using System.Data.Common;
using System.Net;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using WoWAHStats.Services;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task MaterializesOnlyRequestedAnalyticsAndResolvesDayLookbacks()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(request => request.RequestUri!.AbsolutePath.EndsWith('/')
            ? Json(Index((123, "Alliance Auction House")))
            : CommodityAt(May(8, 12), 160));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        await AddUserAsync(db, "user", ("eu", 15));
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        AddAnalyticsSnapshot(db, May(1, 23), 40);
        AddAnalyticsSnapshot(db, May(2), 80);
        await db.SaveChangesAsync();

        using var scope = app.Services.CreateScope();
        await WaitForAuditAsync(db, Finished, 1);
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        Assert.Empty(await db.ItemTimeSlotStatCache.ToListAsync());
        Assert.Empty(await db.ScreenerSlotStatCache.ToListAsync());

        var hour = new UtcSlot(May(8, 12), May(8, 13));
        var hourly = Assert.IsType<ItemTimeSlotStatCache>(await analytics.GetSlotAsync("eu", 123, 1, hour, default));
        Assert.Equal((160L, 1, 4d), (hourly.P5UnitPriceCopper, hourly.SnapshotCount, hourly.AvgListedUnits));
        Assert.Null(await analytics.GetSlotAsync("eu", 123, 1, new UtcSlot(May(8, 11), May(8, 12)), default));
        Assert.Single(await db.ItemTimeSlotStatCache.ToListAsync());

        var week = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, TimeSpan.FromDays(7), default));
        var month = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, TimeSpan.FromDays(30), default));
        Assert.Equal((May(2), May(9), 80L, 160L, 100m), Summary(week));
        Assert.Equal((May(9).AddDays(-30), May(9), 40L, 160L, 300m), Summary(month));
        Assert.Equal(DateTimeKind.Utc, week.StartUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, week.EndUtc.Kind);
        Assert.Single(await db.ItemTimeSlotStatCache.ToListAsync());
        Assert.Equal(2, await db.ScreenerSlotStatCache.CountAsync());

        var weekBounds = new UtcSlot(week.StartUtc, week.EndUtc);
        var whole = Assert.IsType<ItemTimeSlotStatCache>(await analytics.GetSlotAsync("eu", 123, 1, weekBounds, default));
        Assert.Equal((120L, 2), (whole.P5UnitPriceCopper, whole.SnapshotCount));
        var cachedWhole = Assert.IsType<ItemTimeSlotStatCache>(await analytics.GetSlotAsync("eu", 123, 1, weekBounds, default));
        var cachedScreener = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, weekBounds, default));
        Assert.Equal((whole.Id, whole.P5UnitPriceCopper), (cachedWhole.Id, cachedWhole.P5UnitPriceCopper));
        Assert.Equal(week.Id, cachedScreener.Id);
        Assert.Equal(Summary(week), Summary(cachedScreener));
        Assert.Equal(2, await db.ItemTimeSlotStatCache.CountAsync());
        Assert.Equal(2, await db.ScreenerSlotStatCache.CountAsync());

        var all = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, TimeSpan.Zero, default));
        Assert.Equal((May(1, 23), May(8, 12), 40L, 160L, 300m), Summary(all));
        Assert.Null(await analytics.GetScreenerAsync("eu", 123, 2, TimeSpan.Zero, default));
        Assert.Null(await analytics.GetScreenerAsync("eu", 123, 2, weekBounds, default));
        Assert.Equal(3, await db.ScreenerSlotStatCache.CountAsync());
    }

    [Fact]
    public async Task IncludesExactLookbackEndpointsAndCalculatesSpreadBeforeRounding()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        var bounds = new UtcSlot(May(7, 12), May(8, 12));
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        AddAnalyticsSnapshot(db, May(8, 11).AddMinutes(20), 11);
        AddAnalyticsSnapshot(db, May(8, 12), 0);
        AddAnalyticsSnapshot(db, May(8, 13), 999, quantity: 0);
        AddAnalyticsSnapshot(db, bounds.StartUtc.AddTicks(-1), 1000, item: 2);
        AddAnalyticsSnapshot(db, bounds.StartUtc, 10, item: 2);
        AddAnalyticsSnapshot(db, bounds.StartUtc.AddMinutes(20), 11, item: 2);
        AddAnalyticsSnapshot(db, bounds.EndUtc, 12, item: 2);
        AddAnalyticsSnapshot(db, bounds.EndUtc.AddTicks(1), 2000, item: 2);
        await db.SaveChangesAsync();

        using var scope = app.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var day = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, TimeSpan.FromHours(24), default));
        Assert.Equal((bounds.StartUtc, bounds.EndUtc, 11L, 11L, 0m), Summary(day));
        var unaligned = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, TimeSpan.FromHours(3), default));
        Assert.Equal((May(8, 8).AddMinutes(20), May(8, 11).AddMinutes(20), 11L, 11L, 0m), Summary(unaligned));
        var all = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, TimeSpan.Zero, default));
        Assert.Equal((unaligned.EndUtc, unaligned.EndUtc, 11L, 11L, 0m), Summary(all));

        var screen = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 2, bounds, default));
        Assert.Equal((bounds.StartUtc, bounds.EndUtc, 11L, 12L, (12m - 10.5m) / 10.5m * 100), Summary(screen));
        var hit = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 2, bounds, default));
        Assert.Equal(Summary(screen), Summary(hit));

        var whole = Assert.IsType<ItemTimeSlotStatCache>(await analytics.GetSlotAsync("eu", 123, 2, bounds, default));
        Assert.Equal((2, 11L, 11L, 11L, 11L), (whole.SnapshotCount, whole.MinimumUnitPriceCopper,
            whole.P5UnitPriceCopper, whole.P25UnitPriceCopper, whole.MedianUnitPriceCopper));
    }

    [Fact]
    public async Task ImportsInvalidateOnlyEligibleObservationsInEachCachesBounds()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15), ("us", 15));
        var region = "eu";
        var house = 123;
        var item = 1;
        var price = 100L;
        var time = May(8, 11).AddMinutes(20);
        using var provider = new SimulatedBattleNet(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.EndsWith('/'))
                return uri.Host.StartsWith("eu.") ? Json(Index((123, "Alliance Auction House"), (124, "Horde Auction House")))
                    : Json(Index((123, "Alliance Auction House")));

            return uri.Host.StartsWith(region + ".") && uri.AbsolutePath.EndsWith($"/{house}/commodities")
                ? CommodityAt(time, price, item)
                : Json("""{"auctions":[]}""");
        });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var scope = app.Services.CreateScope();
        await WaitForAuditAsync(db, Finished, 1);
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var bounds = new UtcSlot(May(7, 12), May(8, 12));
        var day = TimeSpan.FromHours(24);

        var whole = Assert.IsType<ItemTimeSlotStatCache>(await analytics.GetSlotAsync("eu", 123, 1, bounds, default));
        var screen = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, day, default));
        await ImportAsync(2, May(8, 11).AddMinutes(40), 200, nextItem: 2);
        await ImportAsync(3, May(8, 11).AddMinutes(40), 200, nextHouse: 124);
        await ImportAsync(4, May(8, 11).AddMinutes(40), 200, nextRegion: "us");
        await ImportAsync(5, May(8, 11).AddMinutes(40), 0);
        Assert.Equal(whole.Id, (await db.ItemTimeSlotStatCache.AsNoTracking().SingleAsync()).Id);
        Assert.Equal(screen.Id, (await db.ScreenerSlotStatCache.AsNoTracking().SingleAsync()).Id);
        Assert.Equal(screen.Id, (await analytics.GetScreenerAsync("eu", 123, 1, day, default))?.Id);

        await ImportAsync(6, May(8, 10).AddMinutes(30), 80);
        await AssertPurgedAsync();
        whole = Assert.IsType<ItemTimeSlotStatCache>(await analytics.GetSlotAsync("eu", 123, 1, bounds, default));
        screen = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, day, default));
        Assert.Equal((2, 90L), (whole.SnapshotCount, whole.P5UnitPriceCopper));
        Assert.Equal((bounds.StartUtc, bounds.EndUtc, 80L, 100L, 25m), Summary(screen));

        await ImportAsync(7, May(8, 11).AddMinutes(20), 120);
        await AssertPurgedAsync();
        whole = Assert.IsType<ItemTimeSlotStatCache>(await analytics.GetSlotAsync("eu", 123, 1, bounds, default));
        Assert.Equal(3, whole.SnapshotCount);
        _ = await analytics.GetScreenerAsync("eu", 123, 1, day, default);

        await ImportAsync(8, bounds.EndUtc, 160);
        Assert.Equal(whole.Id, (await db.ItemTimeSlotStatCache.AsNoTracking().SingleAsync()).Id);
        Assert.Empty(await db.ScreenerSlotStatCache.ToListAsync());
        screen = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, day, default));
        Assert.Equal((May(7, 13), May(8, 13), 80L, 160L, 100m), Summary(screen));

        await ImportAsync(9, May(8, 14), 200);
        Assert.Equal(whole.Id, (await db.ItemTimeSlotStatCache.AsNoTracking().SingleAsync()).Id);
        Assert.Equal(screen.Id, (await db.ScreenerSlotStatCache.AsNoTracking().SingleAsync()).Id);
        var newer = Assert.IsType<ScreenerSlotStatCache>(await analytics.GetScreenerAsync("eu", 123, 1, day, default));
        Assert.Equal((May(7, 15), May(8, 15), 80L, 200L, 150m), Summary(newer));
        Assert.Equal(2, await db.ScreenerSlotStatCache.CountAsync());

        async Task ImportAsync(int cycle, DateTime nextTime, long nextPrice, int nextItem = 1, int nextHouse = 123,
            string nextRegion = "eu")
        {
            (time, price, item, house, region) = (nextTime, nextPrice, nextItem, nextHouse, nextRegion);
            app.Clock.Advance(TimeSpan.FromMinutes(30));
            await WaitForAuditAsync(db, Finished, cycle);
        }

        async Task AssertPurgedAsync()
        {
            Assert.Empty(await db.ItemTimeSlotStatCache.ToListAsync());
            Assert.Empty(await db.ScreenerSlotStatCache.ToListAsync());
        }
    }

    [Fact]
    public async Task FailedImportRollsBackSnapshotAndBothCachePurges()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        var price = 100L;
        using var provider = new SimulatedBattleNet(request => request.RequestUri!.AbsolutePath.EndsWith('/')
            ? Json(Index((123, "Alliance Auction House")))
            : CommodityAt(May(8, 11), price));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var scope = app.Services.CreateScope();
        await WaitForAuditAsync(db, Finished, 1);
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var bounds = new UtcSlot(May(8, 11), May(8, 12));
        var whole = await analytics.GetSlotAsync("eu", 123, 1, bounds, default);
        var screen = await analytics.GetScreenerAsync("eu", 123, 1, bounds, default);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_cache_delete BEFORE DELETE ON ScreenerSlotStatCache
            BEGIN SELECT RAISE(ABORT, 'reject screener purge'); END;
            """);
        price = 120;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 2);
        Assert.Equal(100L, (await db.CommodityObservations.AsNoTracking().SingleAsync()).UnitPriceCopper);
        Assert.Single(await db.AuctionHouseImports.ToListAsync());
        Assert.Equal(Assert.IsType<ItemTimeSlotStatCache>(whole).Id, (await db.ItemTimeSlotStatCache.SingleAsync()).Id);
        Assert.Equal(Assert.IsType<ScreenerSlotStatCache>(screen).Id, (await db.ScreenerSlotStatCache.SingleAsync()).Id);

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_cache_delete");
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 3);
        Assert.Equal(2, await db.CommoditySnapshots.CountAsync());
        Assert.Empty(await db.ItemTimeSlotStatCache.ToListAsync());
        Assert.Empty(await db.ScreenerSlotStatCache.ToListAsync());
    }

    [Fact]
    public async Task ConcurrentMaterializationAndImportLeaveOneFreshRowPerResult()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        var secondDownload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDownload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var price = 100L;
        using var provider = new SimulatedBattleNet(request => request.RequestUri!.AbsolutePath.EndsWith('/')
            ? Json(Index((123, "Alliance Auction House")))
            : CommodityAt(May(8, 11), price), beforeAuctionResponse: async (_, cancellationToken) =>
            {
                if (price == 140)
                {
                    secondDownload.TrySetResult();
                    await releaseDownload.Task.WaitAsync(cancellationToken);
                }
            });
        var gate = new SlotReadGate();
        var importWrite = new TransactionProbe(gate);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider)
        {
            DbInterceptors = [gate, importWrite]
        };
        using var scope = app.Services.CreateScope();
        await WaitForAuditAsync(db, Finished, 1);
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var bounds = new UtcSlot(May(8, 11), May(8, 12));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        price = 140;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        Task<ItemTimeSlotStatCache?> first;
        try
        {
            await secondDownload.Task.WaitAsync(timeout.Token);
            first = Task.Run(() => analytics.GetSlotAsync("eu", 123, 1, bounds, timeout.Token), timeout.Token);
            await gate.Reached.Task.WaitAsync(timeout.Token);
            releaseDownload.SetResult();
            await importWrite.Starting.Task.WaitAsync(timeout.Token);
        }
        finally
        {
            releaseDownload.TrySetResult();
            gate.Release.TrySetResult();
        }
        Assert.Equal(100L, (await first)?.P5UnitPriceCopper);
        await WaitForAuditAsync(db, Finished, 2);
        Assert.Empty(await db.ItemTimeSlotStatCache.ToListAsync());

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var whole = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
        {
            await start.Task.WaitAsync(timeout.Token);
            return await analytics.GetSlotAsync("eu", 123, 1, bounds, timeout.Token);
        }, timeout.Token)).ToArray();
        var screens = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
        {
            await start.Task.WaitAsync(timeout.Token);
            return await analytics.GetScreenerAsync("eu", 123, 1, bounds, timeout.Token);
        }, timeout.Token)).ToArray();
        start.SetResult();
        var slots = await Task.WhenAll(whole);
        var summaries = await Task.WhenAll(screens);

        var savedSlot = await db.ItemTimeSlotStatCache.AsNoTracking().SingleAsync();
        var savedScreen = await db.ScreenerSlotStatCache.AsNoTracking().SingleAsync();
        Assert.All(slots, slot => Assert.Equal((savedSlot.Id, 120L, 2), (slot!.Id, slot.P5UnitPriceCopper, slot.SnapshotCount)));
        Assert.All(summaries, summary =>
            Assert.Equal((savedScreen.Id, 120L, 120L), (summary!.Id, summary.LowestHourlyP5Copper, summary.HighestHourlyP5Copper)));
    }

    private static DateTime May(int day, int hour = 0) => new(2026, 5, day, hour, 0, 0, DateTimeKind.Utc);

    private static HttpResponseMessage CommodityAt(DateTime time, long price, int item = 1)
    {
        var response = Json($$$"""{"auctions":[{"item":{"id":{{{item}}}},"unit_price":{{{price}}},"quantity":4}]}""");
        response.Content.Headers.LastModified = time;
        return response;
    }

    private static void AddAnalyticsSnapshot(AppDbContext db, DateTime time, long price, int item = 1, int quantity = 4) =>
        db.CommoditySnapshots.Add(new CommoditySnapshot
        {
            Region = "eu", HouseId = 123, Ruleset = 15, HouseName = "Auction House", DownloadedUtc = time,
            Observations = [new CommodityObservation { ItemId = item, UnitPriceCopper = price, Quantity = quantity }]
        });

    private static (DateTime Start, DateTime End, long Low, long High, decimal? Spread) Summary(ScreenerSlotStatCache row) =>
        (row.StartUtc, row.EndUtc, row.LowestHourlyP5Copper, row.HighestHourlyP5Copper, row.SpreadPercentage);

    private sealed class SlotReadGate : DbCommandInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM \"ItemTimeSlotStatCache\"", StringComparison.Ordinal) && Reached.TrySetResult())
                await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    private sealed class TransactionProbe(SlotReadGate slotRead) : DbTransactionInterceptor
    {
        public TaskCompletionSource Starting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            if (slotRead.Reached.Task.IsCompleted && !slotRead.Release.Task.IsCompleted)
                Starting.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }
}
