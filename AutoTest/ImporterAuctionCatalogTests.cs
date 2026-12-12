using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AutoTest.Utils;
using Core.Data.Entities;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task ImportsRegionalClassLabelsAndRetriesOnlyIncompleteDetails()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        var requests = new ConcurrentQueue<string>();
        var retry = false;
        using var provider = new SimulatedBattleNet(
            request => request.RequestUri!.AbsolutePath.EndsWith('/') ? Json(Index((123, "Alliance"))) : Commodities(765),
            catalog: (request, _) => Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("/item")
                ? CatalogPage(1, ItemResult(765, "Silverleaf")) : CatalogPage(1, MediaResult(1765))),
            classes: request =>
            {
                var uri = request.RequestUri!;
                Assert.Equal("eu.api.blizzard.com", uri.Host);
                Assert.Equal("?namespace=static-forever-eu&locale=en_GB", uri.Query);
                var resource = uri.Segments[^1];
                requests.Enqueue(resource);
                return resource switch
                {
                    "index" => Json("""{"item_classes":[{"id":0,"name":"Consumable"},{"id":7,"name":"Trade Goods"}]}"""),
                    "0" => Json("""{"id":0,"item_subclasses":[{"id":4294967295,"name":"NewItem"},{"id":9,"name":"Other"}]}"""),
                    "7" when !retry => new HttpResponseMessage(HttpStatusCode.BadGateway),
                    "7" => Json("""{"id":7,"item_subclasses":[{"id":9,"name":"Herb"}]}"""),
                    _ => throw new InvalidOperationException()
                };
            });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        await WaitForAuditAsync(db, Finished, 1);
        Assert.Equal(["index", "0", "7"], requests.ToArray());
        Assert.True(await db.BattleNetItemSubclasses.AnyAsync(s => s.ClassId == 0 && s.SubclassId == -1));
        var first = await client.GetStringAsync("/?q=silver");
        Assert.Contains("Subclass 9", first);
        Assert.DoesNotContain("Other", first);
        Assert.Contains("Trade Goods", await client.GetStringAsync("/item/765"));
        Assert.Equal(1, await db.CommoditySnapshots.CountAsync());

        retry = true;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 2);
        client.DefaultRequestHeaders.Remove("Cookie");
        await app.SeedSessionAsync(client);
        var refreshed = await client.GetStringAsync("/?q=silver");
        Assert.Contains("Silverleaf", refreshed);
        Assert.Contains("Herb", refreshed);
        Assert.Contains("Herb", await client.GetStringAsync("/item/765"));
        Assert.Matches(@"<dt>Imported Snapshots</dt>\s*<dd>2</dd>", refreshed);
        Assert.Contains(app.Clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss 'UTC'"), refreshed);
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 3);
        Assert.Equal(["index", "0", "7", "7"], requests.ToArray());
    }

    [Fact]
    public async Task EnrichesCommittedSnapshotsAndRetriesOnlyMissingDataForNewObservations()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        using var logs = new ImportWarnings();
        var requests = new ConcurrentQueue<(string Endpoint, string Id, string Page)>();
        var retryMediaStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var phase = 0;
        var connectionString = db.Database.GetConnectionString()!;

        SimulatedBattleNet CreateProvider() => new(request => request.RequestUri!.AbsolutePath switch
        {
            "/data/wow/ruleset/15/auctions/" => Json(Index((123, "Alliance"), (124, "Horde"), (125, "Blackwater"))),
            "/data/wow/ruleset/15/auctions/123/commodities" => phase switch
            {
                0 => Commodities(765, 769, 770),
                1 => new HttpResponseMessage(HttpStatusCode.NotModified),
                2 => Commodities(771),
                3 or 4 => Commodities(769, 770),
                5 => Commodities(770),
                _ => throw new InvalidOperationException()
            },
            "/data/wow/ruleset/15/auctions/124/commodities" => phase == 0 ? Commodities(765) : Commodities(),
            _ => Json("""{"auctions":[{"item":{"id":1000},"quantity":4}]}""")
        }, catalog: SearchAsync);

        async Task<HttpResponseMessage> SearchAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var parameters = QueryHelpers.ParseQuery(uri.Query);
            Assert.Equal("static-forever-eu", parameters["namespace"].ToString());
            Assert.Equal("en_GB", parameters["locale"].ToString());
            var endpoint = uri.Segments[^1];
            var id = parameters["id"].ToString();
            var page = parameters["_page"].ToString();
            Assert.Equal(id.Split("||").Length, int.Parse(parameters["_pageSize"].ToString()));
            if (endpoint == "media")
            {
                Assert.Equal("item", parameters["tags"].ToString());
                Assert.Equal("1", page);
            }

            requests.Enqueue((endpoint, id, page));
            if (phase == 0)
            {
                if (endpoint == "item")
                {
                    Assert.Equal("765||769||770", id);
                    await using var readDb = database.CreateDbContext();
                    Assert.Equal(4, await readDb.CommodityObservations.CountAsync(cancellationToken));
                    var cycle = await readDb.AuctionImportCycles.SingleAsync(cancellationToken);
                    Assert.Equal(AuctionImportCycleStatus.Completed, cycle.Status);
                    return CatalogPage(1, ItemResult(765, "Silverleaf"), ItemResult(770, "Item 770"));
                }

                return CatalogPage(1, MediaResult(1765), MediaResult(1770, "spell"), MediaResult(1770, icon: false));
            }

            if (phase == 3)
            {
                if (endpoint == "item")
                {
                    await retryMediaStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                }
                else
                {
                    retryMediaStarted.TrySetResult();
                }

                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            var singletonId = int.Parse(id);
            return endpoint == "item"
                ? CatalogPage(1, ItemResult(singletonId, $"Item {singletonId}"))
                : CatalogPage(1, MediaResult(singletonId));
        }

        using (var provider = CreateProvider())
        {
            await using var app = new ImportTestApp(_storage.FullName, connectionString, provider) { LoggerProvider = logs };
            _ = app.Services;
            await WaitForAuditAsync(db, Finished, 1);
            Assert.Equal(2, requests.Count);
            Assert.Contains(("item", "765||769||770", "1"), requests);
            Assert.Contains(("media", "1765||1770", "1"), requests);
            Assert.Contains("Battle.net item search omitted item 769 in static-forever-eu/en_GB.", logs.Warnings);

            var items = await db.BattleNetItems.AsNoTracking().OrderBy(item => item.ItemId).ToArrayAsync();
            Assert.Equal([765, 770], items.Select(item => item.ItemId));
            Assert.Equal(("Silverleaf", 7, 9, "COMMON", 5),
                (items[0].Name, items[0].ClassId, items[0].SubclassId, items[0].Quality, items[0].BaseItemLevel));
            Assert.Equal(app.Clock.GetUtcNow().UtcDateTime, items[0].DownloadedUtc);
            Assert.Equal(DateTimeKind.Utc, items[0].DownloadedUtc.Kind);
            Assert.Equal(1765L, items[0].MediaId);
            var icon = await db.BattleNetMedia.AsNoTracking().SingleAsync();
            Assert.Equal(("item", 1765L), (icon.MediaType, icon.MediaId));

            phase = 1;
            requests.Clear();
            app.Clock.Advance(TimeSpan.FromMinutes(30));
            await WaitForAuditAsync(db, Finished, 2);
            Assert.Empty(requests);

            phase = 2;
            app.Clock.Advance(TimeSpan.FromMinutes(30));
            await WaitForAuditAsync(db, Finished, 3);
            Assert.Equal(2, requests.Count);
            Assert.Contains(("item", "771", "1"), requests);
            Assert.Contains(("media", "1771", "1"), requests);
        }

        phase = 3;
        requests.Clear();
        using var restartedProvider = CreateProvider();
        await using var restarted = new ImportTestApp(_storage.FullName, connectionString, restartedProvider) { LoggerProvider = logs };
        restarted.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 11, 2, 0, 0, TimeSpan.Zero));
        _ = restarted.Services;
        await WaitForAuditAsync(db, Finished, 4);
        Assert.Equal(2, requests.Count);
        Assert.Contains(("item", "769", "1"), requests);
        Assert.Contains(("media", "1770", "1"), requests);
        Assert.Equal(7, await db.CommodityObservations.CountAsync());
        Assert.False(await db.BattleNetItems.AnyAsync(item => item.ItemId == 769));
        Assert.False(await db.BattleNetMedia.AnyAsync(icon => icon.MediaId == 1770));

        phase = 4;
        requests.Clear();
        restarted.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 5);
        Assert.Equal(3, requests.Count);
        Assert.Contains(("item", "769", "1"), requests);
        Assert.Contains(("media", "1770", "1"), requests);
        Assert.Contains(("media", "1769", "1"), requests);
        Assert.Equal("Item 769", await db.BattleNetItems.Where(item => item.ItemId == 769).Select(item => item.Name).SingleAsync());
        Assert.Equal("https://render.worldofwarcraft.com/forever-eu/icons/56/1770.jpg",
            await db.BattleNetMedia.Where(icon => icon.MediaId == 1770).Select(icon => icon.IconUrl).SingleAsync());
        Assert.Equal(3, await db.CommodityObservations.CountAsync(observation => observation.ItemId == 769));

        phase = 5;
        requests.Clear();
        var expired = restarted.Clock.GetUtcNow().UtcDateTime.AddDays(-30);
        await db.BattleNetItems.Where(item => item.ItemId == 770)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.DownloadedUtc, expired));
        await db.BattleNetMedia.Where(icon => icon.MediaId == 1770).ExecuteDeleteAsync();
        Assert.Equal(3, await db.CommodityObservations.CountAsync(observation => observation.ItemId == 770));
        restarted.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 6);
        Assert.Equal(2, requests.Count);
        Assert.Contains(("item", "770", "1"), requests);
        Assert.Contains(("media", "1770", "1"), requests);
        Assert.Equal(4, await (
            from observation in db.CommodityObservations
            join snapshot in db.CommoditySnapshots on observation.SnapshotId equals snapshot.Id
            join item in db.BattleNetItems on new { observation.ItemId, Namespace = "static-forever-" + snapshot.Region, Locale = "en_GB" }
                equals new { item.ItemId, item.Namespace, item.Locale }
            where item.ItemId == 770 && item.DownloadedUtc > expired
            select observation).CountAsync());
    }

    [Fact]
    public async Task CatalogThrottlingSharesRetryAfterWithoutChangingCommittedCycleStatus()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        var catalogCalls = 0;
        var throttle = true;
        using var provider = new SimulatedBattleNet(request =>
            request.RequestUri!.AbsolutePath.EndsWith('/') ? Json(Index((123, "Alliance"))) : Commodities(765),
            catalog: (request, _) =>
            {
                Interlocked.Increment(ref catalogCalls);
                var endpoint = request.RequestUri!.Segments[^1];
                if (endpoint == "item" && throttle)
                {
                    var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                    response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(60));
                    return Task.FromResult(response);
                }

                return Task.FromResult(endpoint == "item"
                    ? CatalogPage(1, ItemResult(765, "Silverleaf"))
                    : CatalogPage(1, MediaResult(1765)));
            });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        _ = app.Services;
        await WaitForAuditAsync(db, Finished, 1);
        var firstCalls = Volatile.Read(ref catalogCalls);
        Assert.InRange(firstCalls, 1, 2);
        Assert.Equal(AuctionImportCycleStatus.Completed, (await db.AuctionImportCycles.SingleAsync()).Status);
        Assert.Single(await db.CommodityObservations.ToListAsync());
        Assert.Empty(await db.BattleNetItems.ToListAsync());

        throttle = false;
        app.Clock.Advance(TimeSpan.FromMinutes(60));
        await WaitForAuditAsync(db, Finished, 2);
        Assert.Equal(2, provider.Paths.Count(path => path == Token));
        Assert.Equal(2, await db.CommodityObservations.CountAsync());
        Assert.Equal(765, (await db.BattleNetItems.SingleAsync()).ItemId);
        Assert.Equal(1765L, (await db.BattleNetMedia.SingleAsync()).MediaId);
    }

    [Fact]
    public async Task MediaSearchBatchesDistinctReferencesAndSharesRowsByMediaType()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        var downloaded = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
        const long mediaBase = 3_000_000_000;
        var itemIds = Enumerable.Range(1, 52).ToArray();
        db.BattleNetItems.AddRange(itemIds.Select(id => new BattleNetItem
        {
            Namespace = "static-forever-eu", Locale = "en_GB", ItemId = id,
            MediaId = id == 1 ? null : mediaBase + id, Name = $"Item {id}", Quality = "COMMON", DownloadedUtc = downloaded
        }));
        db.BattleNetMedia.Add(new BattleNetMedia
        {
            Namespace = "static-forever-eu", Locale = "en_GB", MediaType = "spell", MediaId = mediaBase + 2,
            IconUrl = "https://render.worldofwarcraft.com/forever-eu/icons/56/1.jpg", DownloadedUtc = downloaded
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var batches = new ConcurrentQueue<long[]>();
        var postedItems = itemIds;
        using var provider = new SimulatedBattleNet(request =>
            request.RequestUri!.AbsolutePath.EndsWith('/') ? Json(Index((123, "Alliance"))) : Commodities(postedItems),
            catalog: (request, _) =>
            {
                var uri = request.RequestUri!;
                var parameters = QueryHelpers.ParseQuery(uri.Query);
                var filter = parameters["id"].ToString();
                if (uri.Segments[^1] == "item")
                {
                    var itemId = postedItems[0];
                    Assert.Equal(itemId.ToString(), filter);
                    return Task.FromResult(CatalogPage(1, ItemResult(itemId, $"Item {itemId}", mediaBase + 2)));
                }

                Assert.Equal("item", parameters["tags"].ToString());
                Assert.Equal("1", parameters["_page"].ToString());
                var mediaIds = filter.Split("||").Select(long.Parse).ToArray();
                Assert.Equal(mediaIds.Length, int.Parse(parameters["_pageSize"].ToString()));
                Assert.InRange(mediaIds.Length, 1, 50);
                batches.Enqueue(mediaIds);
                return Task.FromResult(CatalogPage(1, mediaIds.Select(id => MediaResult(id)).ToArray()));
            });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        _ = app.Services;
        await WaitForAuditAsync(db, Finished, 1);

        Assert.Equal([50, 1], batches.Select(batch => batch.Length));
        Assert.Equal(itemIds.Skip(1).Select(id => mediaBase + id), batches.SelectMany(batch => batch));
        Assert.Equal(51, await db.BattleNetMedia.CountAsync(media => media.MediaType == "item"));
        var sharedMedia = await db.BattleNetMedia.SingleAsync(media => media.MediaType == "item" && media.MediaId == mediaBase + 2);
        Assert.Equal($"https://render.worldofwarcraft.com/forever-eu/icons/56/{mediaBase + 2}.jpg", sharedMedia.IconUrl);
        Assert.Equal(2, await db.BattleNetItems.CountAsync(item => item.MediaId == sharedMedia.MediaId));
        Assert.Equal(2, await db.BattleNetMedia.CountAsync(media => media.MediaId == sharedMedia.MediaId));

        postedItems = [53];
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 2);
        Assert.Equal(2, batches.Count);
        Assert.Equal(3, await db.BattleNetItems.CountAsync(item => item.MediaId == sharedMedia.MediaId));
    }

    private static HttpResponseMessage Commodities(params int[] ids)
    {
        var response = Json(JsonSerializer.Serialize(new
        {
            auctions = ids.Select(id => new { item = new { id }, unit_price = 50, quantity = 1 })
        }));
        response.Headers.ETag = new EntityTagHeaderValue("\"catalog-test\"");
        return response;
    }

    private static HttpResponseMessage CatalogPage(int pageCount, params object[] results) =>
        Json(JsonSerializer.Serialize(new { pageCount, results }));

    private static object ItemResult(int id, string name, long? mediaId = null) => new
    {
        data = new
        {
            id, name = new { en_GB = name }, item_class = new { id = 7 }, item_subclass = new { id = 9 },
            quality = new { type = "COMMON" }, level = 5, media = new { id = mediaId ?? id + 1000L }
        }
    };

    private static object MediaResult(long id, string type = "item", bool icon = true) => new
    {
        key = new { href = $"https://eu.api.blizzard.com/data/wow/media/{type}/{id}?namespace=static-versioned-forever-eu" },
        data = new
        {
            id, assets = icon ? new[] { new { key = "icon", value = $"https://render.worldofwarcraft.com/forever-eu/icons/56/{id}.jpg" } } : []
        }
    };

    private sealed class ImportWarnings : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Warnings { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Warnings.Enqueue(formatter(state, exception));
            }
        }

        public void Dispose() { }
    }
}
