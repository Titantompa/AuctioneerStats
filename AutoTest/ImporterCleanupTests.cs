using System.Net;
using System.Net.Http.Headers;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using static AutoTest.StatisticsCacheTestRows;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task PurgesAllDueRowsAtStartupAndHourlyWithoutImportTargets()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, runCleanup: true);
        var cutoff = app.Clock.GetUtcNow().AddHours(1).AddDays(-30);

        AddRetentionRows(db, 1, cutoff.AddDays(-2));
        AddRetentionRows(db, 2, cutoff.AddTicks(-1));
        AddRetentionRows(db, 3, cutoff);
        AddRetentionRows(db, 4, cutoff.AddTicks(1));
        AddRetentionRows(db, 5, cutoff.AddHours(1));
        AddRetentionRows(db, 6, cutoff.AddHours(3));
        await db.SaveChangesAsync();

        _ = app.Services;
        await WaitForAuditAsync(db, Finished, 1);
        await AssertRemainingRowsAsync(db, 4, 5, 6);
        await WaitForCleanupTimerAsync(app.Clock);
        app.Clock.Advance(TimeSpan.FromHours(1) - TimeSpan.FromSeconds(1));
        await AssertRemainingRowsAsync(db, 4, 5, 6);

        app.Clock.Advance(TimeSpan.FromSeconds(1));
        await WaitForCleanupTimerAsync(app.Clock);
        await AssertRemainingRowsAsync(db, 6);

        app.Clock.Advance(TimeSpan.FromHours(1));
        await WaitForCleanupTimerAsync(app.Clock);
        await AssertRemainingRowsAsync(db, 6);
        Assert.Equal([Token], provider.Paths);
    }

    [Fact]
    public async Task PurgesAffectedCachesAndRemovesHousesAfterTheirLastSnapshotExpires()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, runCleanup: true);
        var now = app.Clock.GetUtcNow().UtcDateTime;
        var cutoff = now.AddHours(1).AddDays(-30);

        AddSnapshot("eu", 123, cutoff);
        AddSnapshot("eu", 124, cutoff);
        AddSnapshot("eu", 125, cutoff);
        AddSnapshot("us", 123, now);
        var expiredSnapshotTime = now.AddHours(-2);
        db.CommoditySnapshots.Add(new CommoditySnapshot
        {
            Region = "us", HouseId = 123, Ruleset = 15, HouseName = "Auction House",
            DownloadedUtc = cutoff, UpstreamSnapshotUtc = expiredSnapshotTime,
            Observations = [new CommodityObservation { ItemId = 1, UnitPriceCopper = 100, Quantity = 5 }]
        });
        db.ItemTimeSlotStatCache.Add(ItemSlot(cutoff.AddHours(-1), cutoff, houseId: 123));
        db.ScreenerSlotStatCache.Add(ScreenerSlot(cutoff.AddHours(-1), cutoff, houseId: 124));
        db.ItemTimeSlotStatCache.Add(ItemSlot(expiredSnapshotTime, now.AddHours(1), region: "us"));
        db.ScreenerSlotStatCache.Add(ScreenerSlot(expiredSnapshotTime, now.AddHours(1), region: "us"));
        db.ItemTimeSlotStatCache.Add(ItemSlot(now, now.AddHours(1), region: "us"));
        db.ScreenerSlotStatCache.Add(ScreenerSlot(now, now.AddHours(1), region: "us"));
        db.AuctionHouseIndexes.Add(new AuctionHouseIndex
        {
            Region = "eu", Ruleset = 15, DownloadedUtc = now,
            Houses = [new AuctionHouseIndexEntry { HouseId = 125, Name = "Auction House" }]
        });
        db.AuctionImportCycles.Add(new AuctionImportCycle
        {
            StartedUtc = now,
            Houses = [new AuctionHouseImport { CycleId = 0, Region = "eu", Ruleset = 15, HouseId = 125, HouseName = "Auction House" }]
        });
        await db.SaveChangesAsync();

        _ = app.Services;
        Assert.Equal("us", (await db.CommoditySnapshots.AsNoTracking().SingleAsync()).Region);
        var itemSlot = await db.ItemTimeSlotStatCache.AsNoTracking().SingleAsync();
        var screenerSlot = await db.ScreenerSlotStatCache.AsNoTracking().SingleAsync();
        Assert.Equal(("us", now), (itemSlot.Region, itemSlot.StartUtc));
        Assert.Equal(("us", now), (screenerSlot.Region, screenerSlot.StartUtc));

        var remaining = await db.AuctionHouses.AsNoTracking().SingleAsync();
        Assert.Equal(("us", 123), (remaining.Region, remaining.HouseId));
        Assert.Equal(125, (await db.Set<AuctionHouseIndexEntry>().SingleAsync()).HouseId);
        Assert.Equal(125, (await db.AuctionHouseImports.SingleAsync()).HouseId);

        void AddSnapshot(string region, int houseId, DateTime downloadedUtc)
        {
            db.AuctionHouses.Add(new AuctionHouse { Region = region, HouseId = houseId });
            db.CommoditySnapshots.Add(new CommoditySnapshot
            {
                Region = region, HouseId = houseId, Ruleset = 15, HouseName = "Auction House", DownloadedUtc = downloadedUtc,
                Observations = [new CommodityObservation { ItemId = 1, UnitPriceCopper = 120, Quantity = 10 }]
            });
        }
    }

    [Fact]
    public async Task RemovesFallbackDuringOutageAndRebuildsSnapshotWithoutPurgedValidators()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        var unavailable = true;
        using var provider = new SimulatedBattleNet(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith('/'))
            {
                return unavailable ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    : Json(Index((123, "Alliance Auction House")));
            }

            Assert.Empty(request.Headers.IfNoneMatch);
            Assert.Null(request.Headers.IfModifiedSince);
            return Json("""{"auctions":[{"item":{"id":1},"unit_price":100,"quantity":7}]}""");
        });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, runCleanup: true);
        var now = app.Clock.GetUtcNow().UtcDateTime;
        var due = now.AddDays(-30).AddMinutes(45);
        db.AuctionHouseIndexes.Add(new AuctionHouseIndex
        {
            Region = "eu", Ruleset = 15, DownloadedUtc = due,
            Houses = [new AuctionHouseIndexEntry { HouseId = 123, Name = "Alliance Auction House" }]
        });
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        db.CommoditySnapshots.Add(new CommoditySnapshot
        {
            Region = "eu", Ruleset = 15, HouseId = 123, HouseName = "Alliance RP PVP", DownloadedUtc = due,
            ETag = "\"old\"", UpstreamSnapshotUtc = due
        });
        await db.SaveChangesAsync();

        _ = app.Services;
        await WaitForAuditAsync(db, Finished, 1);
        Assert.Equal([Token, EuRpPvp], provider.Paths);
        Assert.Empty(await db.AuctionHouseIndexes.ToListAsync());
        Assert.Empty(await db.CommoditySnapshots.ToListAsync());

        unavailable = false;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 2);
        Assert.Equal([Token, EuRpPvp, Token, EuRpPvp, EuRpPvp + "123/commodities"], provider.Paths);
        Assert.Single(await db.AuctionHouseIndexes.ToListAsync());
        var replacement = Assert.Single(await db.CommoditySnapshots.Include(snapshot => snapshot.Observations).ToListAsync());
        Assert.Equal(now.AddMinutes(30), replacement.DownloadedUtc);
        Assert.Equal(7, Assert.Single(replacement.Observations).Quantity);
    }

    [Fact]
    public async Task RetriesUnconditionallyWhenCleanupPurgesTheSnapshotDuringARequest()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        var requestInFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldValidatorRequests = 0;
        using var provider = new SimulatedBattleNet(request =>
        {
            if (request.Headers.IfNoneMatch.Count > 0)
            {
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }

            Assert.Null(request.Headers.IfModifiedSince);
            var response = Json("""{"auctions":[]}""");
            response.Headers.ETag = new EntityTagHeaderValue("\"replacement\"");
            return response;
        }, beforeAuctionResponse: async (request, cancellationToken) =>
        {
            if (request.Headers.IfNoneMatch.Any(etag => etag.Tag == "\"old\"") && ++oldValidatorRequests == 2)
            {
                requestInFlight.SetResult();
                await releaseResponse.Task.WaitAsync(cancellationToken);
            }
        });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, runCleanup: true);
        var now = app.Clock.GetUtcNow().UtcDateTime;
        db.AuctionHouseIndexes.Add(new AuctionHouseIndex
        {
            Region = "eu", Ruleset = 15, DownloadedUtc = now,
            Houses = [new AuctionHouseIndexEntry { HouseId = 123, Name = "Alliance Auction House" }]
        });
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        db.CommoditySnapshots.Add(new CommoditySnapshot
        {
            Region = "eu", Ruleset = 15, HouseId = 123, HouseName = "Alliance RP PVP",
            DownloadedUtc = now.AddDays(-30).AddMinutes(90), ETag = "\"old\"", UpstreamSnapshotUtc = now.AddDays(-30)
        });
        await db.SaveChangesAsync();

        _ = app.Services;
        await WaitForAuditAsync(db, Finished, 1);
        await WaitForCleanupTimerAsync(app.Clock);
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await requestInFlight.Task.WaitAsync(TimeSpan.FromSeconds(10));

        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForCleanupTimerAsync(app.Clock);
        Assert.False(await db.CommoditySnapshots.AnyAsync());
        releaseResponse.SetResult();

        await WaitForAuditAsync(db, Finished, 2);
        var replacement = Assert.Single(await db.CommoditySnapshots.AsNoTracking().ToListAsync());
        Assert.Equal("\"replacement\"", replacement.ETag);
        Assert.Equal(now.AddHours(1), replacement.DownloadedUtc);
    }

    private static async Task WaitForCleanupTimerAsync(ImportClock clock)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (clock.PendingCleanupTimers == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
        }
    }

    private static void AddRetentionRows(AppDbContext db, int id, DateTimeOffset timestamp)
    {
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = id });
        db.AuctionHouseIndexes.Add(new AuctionHouseIndex
        {
            Ruleset = id, Region = "eu", DownloadedUtc = timestamp.UtcDateTime,
            Houses = [new AuctionHouseIndexEntry { HouseId = id, Name = "Auction House" }]
        });
        db.CommoditySnapshots.Add(new CommoditySnapshot
        {
            Ruleset = id, Region = "eu", HouseId = id, HouseName = "Auction House", DownloadedUtc = timestamp.UtcDateTime,
            Observations = [new CommodityObservation { ItemId = 1, UnitPriceCopper = 100, Quantity = id }]
        });
        db.BattleNetItems.Add(new BattleNetItem
        {
            Namespace = "static-forever-eu", Locale = "en_GB", ItemId = id, MediaId = id, Name = "Item",
            Quality = "COMMON", DownloadedUtc = timestamp.UtcDateTime
        });
        db.BattleNetItemClasses.Add(new BattleNetItemClass
        {
            Namespace = "static-forever-eu", Locale = "en_GB", ClassId = id, Name = "Category",
            DownloadedUtc = timestamp.UtcDateTime,
            Subclasses = { new BattleNetItemSubclass { SubclassId = 0, Name = "Subtype" } }
        });
        db.BattleNetMedia.Add(new BattleNetMedia
        {
            Namespace = "static-forever-eu", Locale = "en_GB", MediaType = "item", MediaId = id,
            DownloadedUtc = timestamp.UtcDateTime
        });
        db.AuctionImportCycles.Add(new AuctionImportCycle
        {
            StartedUtc = timestamp.UtcDateTime,
            Houses = [new AuctionHouseImport { HouseName = "Auction House", HouseId = id, Region = "eu", Ruleset = id, CycleId = 0 }]
        });
        db.AuditEvents.Add(new AuditEvent { TimestampUtc = timestamp, Origin = "Test", Message = id.ToString() });
    }

    private static async Task AssertRemainingRowsAsync(AppDbContext db, params int[] expected)
    {
        Assert.Equal(expected, await db.AuctionHouses.OrderBy(house => house.HouseId).Select(house => house.HouseId).ToArrayAsync());
        Assert.Equal(expected, await db.AuctionHouseIndexes.OrderBy(index => index.Ruleset).Select(index => index.Ruleset).ToArrayAsync());
        Assert.Equal(expected, await db.Set<AuctionHouseIndexEntry>().OrderBy(house => house.HouseId).Select(house => house.HouseId).ToArrayAsync());
        Assert.Equal(expected, await db.CommoditySnapshots.OrderBy(snapshot => snapshot.HouseId).Select(snapshot => snapshot.HouseId).ToArrayAsync());
        var observations = await db.CommodityObservations.OrderBy(observation => observation.Quantity).AsNoTracking().ToArrayAsync();
        Assert.Equal(expected.Select(id => (long)id), observations.Select(observation => observation.Quantity));
        Assert.All(observations, observation => Assert.Equal(1, observation.ItemId));
        Assert.Equal(expected, await db.BattleNetItems.OrderBy(item => item.ItemId).Select(item => item.ItemId).ToArrayAsync());
        Assert.Equal(expected, await db.BattleNetItemClasses.OrderBy(c => c.ClassId).Select(c => c.ClassId).ToArrayAsync());
        Assert.Equal(expected, await db.BattleNetItemSubclasses.OrderBy(s => s.ClassId).Select(s => s.ClassId).ToArrayAsync());
        Assert.Equal(expected.Select(id => (long)id), await db.BattleNetMedia.OrderBy(media => media.MediaId).Select(media => media.MediaId).ToArrayAsync());
        Assert.Equal(expected.Length, await db.AuctionImportCycles.CountAsync());
        Assert.Equal(expected, await db.AuctionHouseImports.OrderBy(house => house.HouseId).Select(house => house.HouseId).ToArrayAsync());
        Assert.Equal(expected.Select(id => id.ToString()), await db.AuditEvents.Where(entry => entry.Origin == "Test")
            .OrderBy(entry => entry.Id).Select(entry => entry.Message).ToArrayAsync());
    }
}
