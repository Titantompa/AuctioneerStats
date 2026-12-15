using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Importer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WoWAHStats.Services;

namespace AutoTest;

public sealed partial class ImporterAuctionTests : IDisposable
{
    private const string EuPvp = "https://eu.api.blizzard.com/data/wow/ruleset/1/auctions/";
    private const string EuRpPvp = "https://eu.api.blizzard.com/data/wow/ruleset/15/auctions/";
    private const string UsRpPvp = "https://us.api.blizzard.com/data/wow/ruleset/15/auctions/";
    private const string Token = "https://oauth.battle.net/token";
    private const string Finished = "Discarded Battle.net token material locally.";
    private readonly DirectoryInfo _storage = Directory.CreateTempSubdirectory("wowahstats-importer-tests-");

    [Theory]
    [InlineData(null, 30)]
    [InlineData("00:07:00", 7)]
    public async Task DiscoversEachDomainAndImportsAtomicSnapshotsOnSchedule(string? configuredInterval, int intervalMinutes)
    {
        var interval = TimeSpan.FromMinutes(intervalMinutes);
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user-a", ("eu", 1), ("eu", 15), ("us", 15));
        await AddUserAsync(db, "user-b", ("eu", 15));

        var commodityCalls = 0;
        var upstreamTime = new DateTimeOffset(2026, 12, 10, 23, 58, 0, TimeSpan.Zero);
        using var provider = new SimulatedBattleNet(request =>
        {
            var uri = request.RequestUri!;
            var route = uri.GetLeftPart(UriPartial.Path);
            if (route.EndsWith('/'))
            {
                return Json(route == UsRpPvp
                    ? Index((110, "Alliance Auction House"), (123, "Alliance Auction House"))
                    : Index((110, "Alliance Auction House"), (123, "Alliance Auction House"),
                        (124, "Horde Auction House"), (125, "Blackwater Auction House")));
            }

            return route switch
            {
                EuPvp + "110/commodities" => Json("""{"auctions":[]}"""),
                EuRpPvp + "123/commodities" => AllianceSnapshot(request),
                EuRpPvp + "124/commodities" =>
                    Json(JsonSerializer.Serialize(new { _links = new { self = new { href = uri.AbsoluteUri } } })),
                EuRpPvp + "125/commodities" =>
                    Json("""{"auctions":[{"item":{"id":7},"unit_price":100,"quantity":1},{"item":{"id":8},"quantity":4}]}"""),
                UsRpPvp + "123/commodities" => Json("""{"auctions":[{"item":{"id":7},"unit_price":100,"quantity":99}]}"""),
                _ => throw new InvalidOperationException($"Unexpected request to {route}")
            };
        });

        HttpResponseMessage AllianceSnapshot(HttpRequestMessage request)
        {
            var attempt = ++commodityCalls;
            if (attempt > 1)
            {
                Assert.Equal(upstreamTime.AddMinutes(attempt - 2), request.Headers.IfModifiedSince!.Value);
                Assert.Equal($"\"v{attempt - 1}\"", Assert.Single(request.Headers.IfNoneMatch).Tag);
            }

            if (attempt == 3)
            {
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }

            var response = Json(attempt == 1
                ? """{"auctions":[{"item":{"id":7},"unit_price":100,"quantity":2},{"item":{"id":7},"unit_price":100,"quantity":3},{"item":{"id":7},"unit_price":101,"quantity":1}]}"""
                : """{"auctions":[{"item":{"id":7},"unit_price":100,"quantity":7}]}""");
            response.Content.Headers.LastModified = upstreamTime.AddMinutes(attempt - 1);
            response.Headers.ETag = new EntityTagHeaderValue($"\"v{attempt}\"");
            return response;
        }

        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider)
        {
            CommodityPollingInterval = configuredInterval
        };
        _ = app.Services;
        var started = app.Clock.GetUtcNow().UtcDateTime;
        await WaitForAuditAsync(db, Finished, 1);
        Assert.Equal([Token, EuPvp, EuRpPvp, UsRpPvp, EuPvp + "110/commodities", EuRpPvp + "123/commodities",
            EuRpPvp + "124/commodities", EuRpPvp + "125/commodities", UsRpPvp + "123/commodities"], provider.Paths);

        (string, int)[] expectedHouses = [("eu", 110), ("eu", 123), ("eu", 124), ("us", 123)];
        Assert.Equal(expectedHouses, await ReadHouseKeysAsync());

        app.Clock.Advance(interval - TimeSpan.FromSeconds(1));
        Assert.Single(provider.Paths, path => path == Token);
        app.Clock.Advance(TimeSpan.FromSeconds(1));
        await WaitForAuditAsync(db, Finished, 2);
        app.Clock.Advance(interval);
        await WaitForAuditAsync(db, Finished, 3);

        Assert.Equal(expectedHouses, await ReadHouseKeysAsync());
        var indexes = await db.AuctionHouseIndexes.Include(index => index.Houses).ToListAsync();
        Assert.Equal(3, indexes.Count);
        Assert.Contains(indexes, index => index.Region == "eu" && index.Ruleset == 15
            && index.DownloadedUtc == started && index.Houses.Any(house => house.HouseId == 123 && house.Name == "Alliance Auction House"));

        var snapshots = await db.CommoditySnapshots.Include(snapshot => snapshot.Observations).ToListAsync();
        var euAlliance = snapshots.Where(snapshot => snapshot.Region == "eu" && snapshot.HouseId == 123)
            .OrderBy(snapshot => snapshot.DownloadedUtc).ToArray();
        Assert.Equal([started, started + interval], euAlliance.Select(snapshot => snapshot.DownloadedUtc));
        Assert.All(euAlliance, snapshot => Assert.Equal("Alliance RP PVP", snapshot.HouseName));
        Assert.Equal(DateTimeKind.Utc, euAlliance[0].DownloadedUtc.Kind);
        Assert.Equal(upstreamTime.UtcDateTime, euAlliance[0].UpstreamSnapshotUtc!.Value);
        Assert.Equal(DateTimeKind.Utc, euAlliance[0].UpstreamSnapshotUtc!.Value.Kind);
        Assert.Equal(2, euAlliance[0].Observations.Count);
        Assert.Equal(5, euAlliance[0].Observations.Single(entry => entry.UnitPriceCopper == 100).Quantity);
        Assert.Equal(7, Assert.Single(euAlliance[1].Observations).Quantity);

        var empty = snapshots.Where(snapshot => snapshot.HouseId is 110 or 124).ToArray();
        Assert.Equal(6, empty.Length);
        Assert.All(empty, snapshot => Assert.Empty(snapshot.Observations));
        Assert.DoesNotContain(snapshots, snapshot => snapshot.HouseId == 125);
        Assert.Contains(snapshots, snapshot => snapshot.Region == "us" && snapshot.HouseId == 123);
        Assert.Contains(await db.AuditEvents.ToListAsync(), entry => entry.Message.Contains("malformed response")
            && entry.Message.Contains("eu/15/125") && entry.Origin == "Importer" && entry.TimestampUtc.Offset == TimeSpan.Zero);

        var cycles = await db.AuctionImportCycles.OrderBy(cycle => cycle.StartedUtc)
            .Include(cycle => cycle.Houses).ToArrayAsync();
        Assert.Equal(3, cycles.Length);
        Assert.All(cycles, cycle =>
        {
            Assert.Equal(AuctionImportCycleStatus.Completed, cycle.Status);
            Assert.NotNull(cycle.FinishedUtc);
        });
        var imported = cycles[0].Houses.Single(house => house.Region == "eu" && house.HouseId == 123);
        Assert.Equal(AuctionHouseImportStatus.Imported, imported.Status);
        Assert.Equal(3, imported.ListingsProcessed);
        Assert.Equal(2, imported.ObservationsSaved);
        Assert.True(imported.DownloadBytes > 0);
        Assert.True(imported.ElapsedMilliseconds >= 0);
        var failed = cycles[0].Houses.Single(house => house.HouseId == 125);
        Assert.Equal(AuctionHouseImportStatus.Failed, failed.Status);
        Assert.Null(failed.ListingsProcessed);
        Assert.Equal(0, failed.ObservationsSaved);
        var unchanged = cycles[2].Houses.Single(house => house.Region == "eu" && house.HouseId == 123);
        Assert.Equal(AuctionHouseImportStatus.Unchanged, unchanged.Status);
        Assert.Equal(304, unchanged.HttpStatus);
        Assert.Equal(0, unchanged.DownloadBytes);

        async Task<(string, int)[]> ReadHouseKeysAsync()
        {
            var houses = await db.AuctionHouses.OrderBy(house => house.Region).ThenBy(house => house.HouseId).ToArrayAsync();
            return houses.Select(house => (house.Region, house.HouseId)).ToArray();
        }
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:01:00")]
    [InlineData("50.00:00:00")]
    public async Task RejectsInvalidCommodityPollingIntervalsAtStartup(string configuredInterval)
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider)
        {
            CommodityPollingInterval = configuredInterval
        };

        var error = Assert.Throws<OptionsValidationException>(() => app.CreateHttpsClient());
        Assert.Contains("BattleNet:CommodityPollingInterval", error.Message);
    }

    [Fact]
    public async Task RefreshesIndexesDailyAndFallsBackOnlyWhileTheSavedIndexIsYoungerThanThirtyDays()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        var providerIsUnavailable = false;
        using var provider = new SimulatedBattleNet(request =>
        {
            var route = request.RequestUri!.GetLeftPart(UriPartial.Path);
            return route switch
            {
                EuRpPvp when !providerIsUnavailable => Json(Index((123, "Alliance Auction House"))),
                EuRpPvp or UsRpPvp => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                EuRpPvp + "123/commodities" => Json("""{"auctions":[]}"""),
                _ => throw new InvalidOperationException($"Unexpected request to {route}")
            };
        });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        _ = app.Services;
        var started = app.Clock.GetUtcNow().UtcDateTime;
        await WaitForAuditAsync(db, Finished, 1);
        app.Clock.Advance(TimeSpan.FromHours(23.5));
        await WaitForAuditAsync(db, Finished, 2);
        Assert.Single(provider.Paths, path => path == EuRpPvp);

        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 3);
        Assert.Equal(2, provider.Paths.Count(path => path == EuRpPvp));
        Assert.Equal([started, started.AddDays(1)], await db.AuctionHouseIndexes
            .OrderBy(index => index.DownloadedUtc).Select(index => index.DownloadedUtc).ToArrayAsync());

        providerIsUnavailable = true;
        await AddUserAsync(db, "second-user", ("us", 15));
        app.Clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 4);
        Assert.Equal(4, provider.Paths.Count(path => path == EuRpPvp + "123/commodities"));
        Assert.Single(provider.Paths, path => path == UsRpPvp);
        Assert.Equal(started.AddDays(1), await db.AuctionHouseIndexes.MaxAsync(index => index.DownloadedUtc));

        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 5);
        Assert.Equal(4, provider.Paths.Count(path => path == EuRpPvp + "123/commodities"));
        Assert.Equal(2, db.AuctionHouseIndexes.Count());
        Assert.Contains(await db.AuditEvents.ToListAsync(), entry => entry.Message.Contains("Using the saved index."));

        providerIsUnavailable = false;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 6);
        Assert.Equal(5, provider.Paths.Count(path => path == EuRpPvp + "123/commodities"));
        Assert.Equal(3, db.AuctionHouseIndexes.Count());
    }

    [Fact]
    public async Task HonorsRetryAfterAndResumesOnTheNextEligibleCycle()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));

        var limited = false;
        using var provider = new SimulatedBattleNet(request =>
        {
            var route = request.RequestUri!.GetLeftPart(UriPartial.Path);
            if (route == EuRpPvp)
            {
                return Json(Index((123, "Alliance Auction House"), (124, "Horde Auction House")));
            }

            if (!limited)
            {
                limited = true;
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(60));
                return response;
            }

            return Json("""{"auctions":[]}""");
        });

        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        _ = app.Services;
        await WaitForAuditAsync(db, Finished, 1);
        Assert.Equal([Token, EuRpPvp, EuRpPvp + "123/commodities"], provider.Paths);
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 2);
        Assert.Equal([Token, EuRpPvp, EuRpPvp + "123/commodities", Token, EuRpPvp + "123/commodities", EuRpPvp + "124/commodities"],
            provider.Paths);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.Unauthorized, false)]
    [InlineData(false, HttpStatusCode.OK, true)]
    public async Task FailedTokenAcquisitionWritesAnAuditEventAndSkipsAuctionRequests(
        bool explicitCredentials, HttpStatusCode tokenStatus, bool omitToken)
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected auction request"),
            explicitCredentials, tokenStatus, omitToken);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, explicitCredentials);
        _ = app.Services;

        await WaitForAuditAsync(db, omitToken
            ? "Battle.net token acquisition failed. The response contained no access token."
            : "Battle.net token acquisition failed (HTTP 401).", 1);
        Assert.Equal([Token], provider.Paths);
    }

    private static async Task AddUserAsync(AppDbContext db, string id, params (string Region, int Ruleset)[] domains)
    {
        db.BattleNetUsers.Add(new BattleNetUser(id));
        db.BattleNetUserDomains.AddRange(domains.Select(domain => new BattleNetUserDomain(id, domain.Region, domain.Ruleset)));
        await db.SaveChangesAsync();
    }

    private static async Task WaitForAuditAsync(AppDbContext db, string message, int count)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (await db.AuditEvents.CountAsync(entry => entry.Message == message, timeout.Token) < count)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
        }
    }

    private static string Index(params (int Id, string Name)[] houses) =>
        JsonSerializer.Serialize(new { auctions = houses.Select(house => new { id = house.Id, name = new { en_GB = house.Name } }) });

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public void Dispose() => _storage.Delete(recursive: true);

    private sealed class ImportTestApp(
        string dataDirectory, string connectionString, SimulatedBattleNet provider, bool explicitCredentials = false,
        bool runCleanup = false)
        : TestWebApp(dataDirectory, runImporter: true)
    {
        public ImportClock Clock { get; } = new();
        public string? CommodityPollingInterval { get; init; }
        public int? MaxLevels { get; init; }
        public int? MaxPriceBands { get; init; }
        public ILoggerProvider? LoggerProvider { get; init; }
        public IReadOnlyList<IInterceptor> DbInterceptors { get; init; } = [];

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            if (CommodityPollingInterval is { } interval)
                builder.UseSetting("BattleNet:CommodityPollingInterval", interval);
            if (MaxLevels is { } limit)
                builder.UseSetting("LiquidityDepth:MaxLevels", limit.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (MaxPriceBands is { } bands)
                builder.UseSetting("IntradayChart:MaxPriceBands", bands.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ClientID"] = "legacy-client",
                ["ClientSecret"] = "legacy-secret",
                ["BattleNet:ClientId"] = "explicit-client",
                ["BattleNet:ClientSecret"] = explicitCredentials ? "explicit-secret" : ""
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContextFactory<AppDbContext>(options =>
                    options.UseSqlite(connectionString).AddInterceptors(DbInterceptors));
                services.AddSingleton<TimeProvider>(Clock);
                services.AddHttpClient(BattleNetAuctionWorker.ClientName).ConfigurePrimaryHttpMessageHandler(() => provider);
                if (!runCleanup)
                {
                    services.Remove(services.Single(service => service.ImplementationType == typeof(DownloadedDataCleanup)));
                }
                if (LoggerProvider is not null)
                {
                    services.AddSingleton(LoggerProvider);
                }
            });
        }
    }

    private sealed class SimulatedBattleNet(
        Func<HttpRequestMessage, HttpResponseMessage> auctions, bool explicitCredentials = false,
        HttpStatusCode tokenStatus = HttpStatusCode.OK, bool omitToken = false,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? catalog = null,
        Func<HttpRequestMessage, CancellationToken, Task>? beforeAuctionResponse = null,
        Func<HttpRequestMessage, HttpResponseMessage>? classes = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? crafting = null,
        Func<HttpRequestMessage, HttpResponseMessage>? itemDetails = null) : HttpMessageHandler
    {
        private readonly ConcurrentQueue<string> _paths = new();
        public string[] Paths => _paths.ToArray();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.GetLeftPart(UriPartial.Path);
            if (path == Token)
            {
                _paths.Enqueue(path);
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
                var credentials = explicitCredentials ? "explicit-client:explicit-secret" : "legacy-client:legacy-secret";
                Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials)), request.Headers.Authorization?.Parameter);
                Assert.Equal("grant_type=client_credentials", await request.Content!.ReadAsStringAsync(cancellationToken));
                return new HttpResponseMessage(tokenStatus)
                {
                    Content = new StringContent(omitToken ? "{}" : """{"access_token":"test-access-token"}""")
                };
            }

            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("test-access-token", request.Headers.Authorization?.Parameter);
            if (uri.AbsolutePath.StartsWith("/data/wow/profession/", StringComparison.Ordinal)
                || uri.AbsolutePath.StartsWith("/data/wow/recipe/", StringComparison.Ordinal))
            {
                Assert.Equal("eu.api.blizzard.com", uri.Host);
                Assert.Equal("?namespace=static-forever-eu&locale=en_GB", uri.Query);
                return crafting is null
                    ? Json("""{"professions":[]}""")
                    : await crafting(request, cancellationToken);
            }
            if (uri.AbsolutePath.StartsWith("/data/wow/item-class/", StringComparison.Ordinal))
            {
                return classes?.Invoke(request) ?? (uri.AbsolutePath.EndsWith("/index", StringComparison.Ordinal)
                    ? Json("""{"item_classes":[{"id":7,"name":"Trade Goods"}]}""")
                    : Json("""{"id":7,"item_subclasses":[]}"""));
            }
            if (uri.AbsolutePath.StartsWith("/data/wow/item/", StringComparison.Ordinal))
            {
                Assert.Equal("?namespace=static-forever-eu&locale=en_GB", uri.Query);
                return itemDetails?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            if (uri.AbsolutePath.StartsWith("/data/wow/search/", StringComparison.Ordinal))
            {
                return catalog is null
                    ? Json("""{"pageCount":0,"results":[]}""")
                    : await catalog(request, cancellationToken);
            }

            _paths.Enqueue(path);
            Assert.Equal($"?namespace=dynamic-forever-{uri.Host.Split('.')[0]}", uri.Query);
            if (beforeAuctionResponse is not null)
            {
                await beforeAuctionResponse(request, cancellationToken);
            }
            return auctions(request);
        }
    }

    private sealed class ImportClock : TimeProvider
    {
        private long _ticks = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero).Ticks;
        private readonly ConcurrentDictionary<ImportTimer, TimeSpan> _timers = new();
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public void SetUtcNow(DateTimeOffset utcNow) => Interlocked.Exchange(ref _ticks, utcNow.UtcTicks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ImportTimer(callback, state, GetUtcNow() + dueTime, period, this);
            _timers.TryAdd(timer, period);
            return timer;
        }

        public int PendingCleanupTimers => _timers.Values.Count(period => period == Timeout.InfiniteTimeSpan);

        public void Advance(TimeSpan interval)
        {
            Interlocked.Add(ref _ticks, interval.Ticks);
            foreach (var timer in _timers.Keys)
            {
                timer.Tick(GetUtcNow());
            }
        }

        private sealed class ImportTimer(TimerCallback callback, object? state, DateTimeOffset next, TimeSpan period,
            ImportClock clock) : ITimer
        {
            private DateTimeOffset _next = next;
            private volatile bool _disposed;

            public void Tick(DateTimeOffset now)
            {
                if (!_disposed && now >= _next)
                {
                    if (period == Timeout.InfiniteTimeSpan)
                    {
                        Dispose();
                    }
                    else
                    {
                        _next += period * ((now - _next).Ticks / period.Ticks + 1);
                    }
                    callback(state);
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose()
            {
                _disposed = true;
                clock._timers.TryRemove(this, out _);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
