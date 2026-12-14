using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Core.Data;
using Core.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Importer;

public sealed class BattleNetImporterOptions
{
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public TimeSpan CommodityPollingInterval { get; set; } = TimeSpan.FromMinutes(30);
}

public sealed partial class BattleNetAuctionWorker(
    IHttpClientFactory clients,
    IOptions<BattleNetImporterOptions> options,
    IDbContextFactory<AppDbContext> contexts,
    TimeProvider clock,
    ILogger<BattleNetAuctionWorker> logger) : BackgroundService
{
    public const string ClientName = "BattleNetImporter";
    private const string TokenEndpoint = "https://oauth.battle.net/token";
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Retention = DownloadedDataRetention.Lifetime;
    private long _retryAfterUtcTicks;
    private bool CanRequest => clock.GetUtcNow().UtcTicks >= Interlocked.Read(ref _retryAfterUtcTicks);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var auctionInterval = options.Value.CommodityPollingInterval;
        var nextAuctionUtc = clock.GetUtcNow().UtcDateTime;
        _nextCraftingCheckUtc = nextAuctionUtc + CraftingCheckInterval;
        using var auctionTimer = new PeriodicTimer(auctionInterval, clock);
        using var craftingTimer = new PeriodicTimer(CraftingCheckInterval, clock);
        Task<bool>? auctionTick = null;
        Task<bool>? craftingTick = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var pollAuctions = now >= nextAuctionUtc;
            var checkCrafting = now >= _nextCraftingCheckUtc;
            if (pollAuctions)
                nextAuctionUtc = NextScheduledCheck(nextAuctionUtc, now, auctionInterval);
            if (checkCrafting)
            {
                _nextCraftingCheckUtc = NextScheduledCheck(_nextCraftingCheckUtc, now, CraftingCheckInterval);
                _checkedCraftingDiscovery.Clear();
                _craftingDiscoveryPending = true;
            }

            if (pollAuctions || checkCrafting)
            {
                try
                {
                    await ImportAsync(pollAuctions, stoppingToken);
                }
                catch (Exception error) when (error is DbUpdateException or SqliteException)
                {
                    logger.LogError(error, "The Battle.net import cycle could not complete its SQLite operations.");
                }
            }

            auctionTick ??= auctionTimer.WaitForNextTickAsync(stoppingToken).AsTask();
            craftingTick ??= craftingTimer.WaitForNextTickAsync(stoppingToken).AsTask();
            await Task.WhenAny(auctionTick, craftingTick);
            if (auctionTick.IsCompleted && await auctionTick)
                auctionTick = null;
            if (craftingTick.IsCompleted && await craftingTick)
                craftingTick = null;
        }
    }

    private static DateTime NextScheduledCheck(DateTime scheduled, DateTime now, TimeSpan interval) =>
        scheduled.AddTicks(interval.Ticks * ((now - scheduled).Ticks / interval.Ticks + 1));

    private async Task ImportAsync(bool pollAuctions, CancellationToken cancellationToken)
    {
        if (!CanRequest)
            return;

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var domains = !pollAuctions ? [] : await db.BattleNetUserDomains.Select(domain => new { domain.Region, domain.Ruleset })
            .Distinct().OrderBy(domain => domain.Region).ThenBy(domain => domain.Ruleset).ToListAsync(cancellationToken);
        if (domains.Count == 0 && !_craftingDiscoveryPending && !_craftingRetriesPending)
            return;

        var cycle = domains.Count == 0 ? null : new AuctionImportCycle { StartedUtc = clock.GetUtcNow().UtcDateTime };
        if (cycle is not null)
        {
            db.AuctionImportCycles.Add(cycle);
            await db.SaveChangesAsync(cancellationToken);
        }
        using var client = clients.CreateClient(ClientName);
        var token = await GetTokenAsync(client, cancellationToken);
        if (token is null)
        {
            if (cycle is not null)
            {
                var status = CanRequest ? AuctionImportCycleStatus.TokenUnavailable : AuctionImportCycleStatus.RateLimited;
                await FinishCycleAsync(db, cycle, status, cancellationToken);
            }
            return;
        }

        client.DefaultRequestHeaders.Authorization = token;
        try
        {
            if (cycle is null)
            {
                await ImportCraftingAsync(client, cancellationToken);
                return;
            }

            var indexes = new List<AuctionHouseIndex>();
            foreach (var domain in domains)
            {
                var index = await GetIndexAsync(db, client, domain.Region, domain.Ruleset, cancellationToken);
                if (index is not null)
                {
                    indexes.Add(index);
                }

                if (!CanRequest)
                {
                    await FinishCycleAsync(db, cycle, AuctionImportCycleStatus.RateLimited, cancellationToken);
                    return;
                }
            }

            var fetchedHouses = new HashSet<(string Region, int HouseId)>();
            var newItems = new Dictionary<string, HashSet<int>>();
            foreach (var index in indexes)
            {
                foreach (var house in BattleNetAuctions.SelectHouses(index))
                {
                    if (index.DownloadedUtc <= clock.GetUtcNow().UtcDateTime - Retention
                        || !await db.AuctionHouseIndexes.AnyAsync(saved => saved.Id == index.Id, cancellationToken))
                    {
                        break;
                    }

                    if (fetchedHouses.Add((index.Region, house.Id)))
                    {
                        var attempt = new AuctionHouseImport
                        {
                            CycleId = cycle.Id,
                            Region = index.Region,
                            Ruleset = index.Ruleset,
                            HouseId = house.Id,
                            HouseName = house.Name
                        };
                        var snapshot = await ImportHouseAsync(db, client, attempt, cancellationToken);
                        if (snapshot is { Observations.Count: > 0 })
                        {
                            if (!newItems.TryGetValue(snapshot.Region, out var itemIds))
                            {
                                itemIds = [];
                                newItems.Add(snapshot.Region, itemIds);
                            }

                            itemIds.UnionWith(snapshot.Observations.Select(observation => observation.ItemId));
                        }
                    }

                    if (!CanRequest)
                    {
                        await FinishCycleAsync(db, cycle, AuctionImportCycleStatus.RateLimited, cancellationToken);
                        return;
                    }
                }
            }

            await FinishCycleAsync(db, cycle, AuctionImportCycleStatus.Completed, cancellationToken);
            foreach (var (region, itemIds) in newItems)
            {
                await ImportCatalogAsync(client, region, itemIds, cancellationToken);
                await ImportClassesAsync(client, region, cancellationToken);
            }
            await ImportCraftingAsync(client, cancellationToken);
        }
        finally
        {
            client.DefaultRequestHeaders.Authorization = null;
            await AuditAsync("Discarded Battle.net token material locally.", cancellationToken);
        }
    }

    private async Task FinishCycleAsync(
        AppDbContext db, AuctionImportCycle cycle, AuctionImportCycleStatus status, CancellationToken cancellationToken)
    {
        db.Attach(cycle);
        cycle.Status = status;
        cycle.FinishedUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<AuthenticationHeaderValue?> GetTokenAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var credentials = options.Value;
        if (credentials.ClientId is null || credentials.ClientSecret is null)
        {
            await AuditAsync("Battle.net token acquisition failed because OAuth credentials are missing.", cancellationToken);
            return null;
        }

        await AuditAsync("Requesting a Battle.net application access token.", cancellationToken);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint);
            var credentialsBytes = Encoding.UTF8.GetBytes($"{credentials.ClientId}:{credentials.ClientSecret}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentialsBytes));
            request.Content = new FormUrlEncodedContent([new("grant_type", "client_credentials")]);
            using var response = await SendAsync(client, request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var accessToken = (await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken))?.AccessToken;

            if (string.IsNullOrWhiteSpace(accessToken))
            {
                await AuditAsync("Battle.net token acquisition failed. The response contained no access token.", cancellationToken);
                return null;
            }

            var authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            await AuditAsync("Obtained a Battle.net application access token.", cancellationToken);
            return authorization;
        }
        catch (Exception error) when (IsDownloadFailure(error, cancellationToken))
        {
            await AuditAsync($"Battle.net token acquisition failed{FailureSuffix(error)}.", cancellationToken);
            return null;
        }
    }

    private async Task<AuctionHouseIndex?> GetIndexAsync(
        AppDbContext db, HttpClient client, string region, int ruleset, CancellationToken cancellationToken)
    {
        var saved = await LoadLatestIndexAsync();

        if (saved is not null && saved.DownloadedUtc > clock.GetUtcNow().UtcDateTime.AddDays(-1))
        {
            return saved;
        }

        var target = $"{region}/{ruleset}";
        try
        {
            using var request = CreateRequest(region, ruleset, "");
            using var response = await SendAsync(client, request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var downloadedUtc = clock.GetUtcNow().UtcDateTime;
            var index = new AuctionHouseIndex
            {
                Region = region,
                Ruleset = ruleset,
                DownloadedUtc = downloadedUtc,
                Houses = await BattleNetAuctions.ReadIndexAsync(response.Content, cancellationToken)
            };
            db.AuctionHouseIndexes.Add(index);
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
            await AuditAsync($"Downloaded the Battle.net auction-house index for {target} ({index.Houses.Count} houses).", cancellationToken);
            return index;
        }
        catch (Exception error) when (IsDownloadFailure(error, cancellationToken))
        {
            saved = await LoadLatestIndexAsync();
            if (saved is not null && saved.DownloadedUtc > clock.GetUtcNow().UtcDateTime - Retention)
            {
                await AuditAsync($"Auction-house index download for {target} failed{FailureSuffix(error)}. Using the saved index.", cancellationToken);
                return saved;
            }

            await AuditAsync($"Auction-house index download for {target} failed{FailureSuffix(error)}. No eligible index is available.", cancellationToken);
            return null;
        }

        Task<AuctionHouseIndex?> LoadLatestIndexAsync() => db.AuctionHouseIndexes.AsNoTracking().Include(index => index.Houses)
            .Where(index => index.Region == region && index.Ruleset == ruleset)
            .OrderByDescending(index => index.DownloadedUtc).ThenByDescending(index => index.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<CommoditySnapshot?> ImportHouseAsync(
        AppDbContext db, HttpClient client, AuctionHouseImport attempt, CancellationToken cancellationToken)
    {
        var (region, ruleset, houseId) = (attempt.Region, attempt.Ruleset, attempt.HouseId);
        var target = $"{region}/{ruleset}/{houseId}";
        var started = clock.GetTimestamp();
        var cutoff = clock.GetUtcNow().UtcDateTime - Retention;
        var latest = await db.CommoditySnapshots.AsNoTracking()
            .Where(snapshot => snapshot.Region == region && snapshot.HouseId == houseId && snapshot.Ruleset == ruleset
                && snapshot.DownloadedUtc > cutoff)
            .OrderByDescending(snapshot => snapshot.DownloadedUtc).ThenByDescending(snapshot => snapshot.Id)
            .FirstOrDefaultAsync(cancellationToken);
        string message;
        CommoditySnapshot? snapshot = null;
        try
        {
            using var request = CreateRequest(region, ruleset, $"{houseId}/commodities");
            if (EntityTagHeaderValue.TryParse(latest?.ETag, out var etag))
            {
                request.Headers.IfNoneMatch.Add(etag);
            }
            request.Headers.IfModifiedSince = latest?.UpstreamSnapshotUtc;
            var hasValidator = request.Headers.IfNoneMatch.Count > 0 || request.Headers.IfModifiedSince.HasValue;

            using var conditionalResponse = await SendAsync(client, request, cancellationToken);
            // Cleanup can remove the snapshot while Battle.net is handling the conditional request.
            using var retry = conditionalResponse.StatusCode == HttpStatusCode.NotModified && hasValidator && latest is not null
                && !await db.CommoditySnapshots.AnyAsync(saved => saved.Id == latest.Id, cancellationToken)
                ? CreateRequest(region, ruleset, $"{houseId}/commodities")
                : null;
            using var retryResponse = retry is null ? null : await SendAsync(client, retry, cancellationToken);
            var response = retryResponse ?? conditionalResponse;
            attempt.HttpStatus = (int)response.StatusCode;
            attempt.DownloadBytes = response.StatusCode == HttpStatusCode.NotModified
                ? 0
                : (await response.Content.ReadAsStreamAsync(cancellationToken)).Length;
            if (response.StatusCode == HttpStatusCode.NotModified && hasValidator && retry is null)
            {
                attempt.Status = AuctionHouseImportStatus.Unchanged;
                attempt.ListingsProcessed = 0;
                attempt.ObservationsSaved = 0;
                message = $"Battle.net commodities for {target} were unchanged.";
            }
            else
            {
                response.EnsureSuccessStatusCode();
                var downloadedUtc = clock.GetUtcNow().UtcDateTime;
                var (listingCount, observations) = await BattleNetAuctions.ReadObservationsAsync(
                    response.Content, request.RequestUri!, cancellationToken);
                snapshot = new CommoditySnapshot
                {
                    Region = region,
                    Ruleset = ruleset,
                    HouseId = houseId,
                    HouseName = attempt.HouseName,
                    DownloadedUtc = downloadedUtc,
                    UpstreamSnapshotUtc = response.Content.Headers.LastModified?.UtcDateTime,
                    ETag = response.Headers.ETag?.ToString(),
                    Observations = observations
                };
                db.CommoditySnapshots.Add(snapshot);
                attempt.Status = AuctionHouseImportStatus.Imported;
                attempt.ListingsProcessed = listingCount;
                attempt.ObservationsSaved = observations.Count;
                message = $"Imported Battle.net commodities for {target} ({observations.Count} observations).";
            }
        }
        catch (Exception error) when (IsDownloadFailure(error, cancellationToken))
        {
            attempt.Status = AuctionHouseImportStatus.Failed;
            attempt.ObservationsSaved = 0;
            message = $"Battle.net commodity download for {target} failed{FailureSuffix(error)}.";
        }

        attempt.ElapsedMilliseconds = (long)clock.GetElapsedTime(started).TotalMilliseconds;
        db.AuctionHouseImports.Add(attempt);
        await using (var transaction = snapshot is null ? null : await db.Database.BeginTransactionAsync(cancellationToken))
        {
            if (transaction is not null)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO AuctionHouses (Region, HouseId) VALUES ({region}, {houseId})
                    ON CONFLICT (Region, HouseId) DO NOTHING;
                    """, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            if (snapshot is { Observations.Count: > 0 })
                await AuctionStatisticsInvalidation.ForImportAsync(db, snapshot, cancellationToken);

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        db.ChangeTracker.Clear();
        await AuditAsync(message, cancellationToken);
        return snapshot;
    }

    private static HttpRequestMessage CreateRequest(string region, int ruleset, string suffix) =>
        new(HttpMethod.Get, $"https://{region}.api.blizzard.com/data/wow/ruleset/{ruleset}/auctions/{suffix}?namespace=dynamic-forever-{region}");

    private async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.TooManyRequests
            || response.StatusCode == HttpStatusCode.ServiceUnavailable && response.Headers.RetryAfter is not null)
        {
            var now = clock.GetUtcNow();
            var retryAfter = response.Headers.RetryAfter;
            var until = (retryAfter?.Date ?? now.Add(retryAfter?.Delta ?? DefaultRetryDelay)).UtcTicks;
            long previous;
            do
            {
                previous = Interlocked.Read(ref _retryAfterUtcTicks);
            } while (until > previous && Interlocked.CompareExchange(ref _retryAfterUtcTicks, until, previous) != previous);
        }

        return response;
    }

    private static bool IsDownloadFailure(Exception error, CancellationToken cancellationToken) =>
        error is HttpRequestException or JsonException or FormatException or OverflowException
        || error is OperationCanceledException && !cancellationToken.IsCancellationRequested;

    private static string FailureSuffix(Exception error) => error switch
    {
        HttpRequestException { StatusCode: { } status } => $" (HTTP {(int)status})",
        JsonException or OverflowException => " (malformed response)",
        OperationCanceledException => " (timeout)",
        _ => ""
    };

    private async Task AuditAsync(string message, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.AuditEvents.Add(new AuditEvent
        {
            TimestampUtc = clock.GetUtcNow(),
            Origin = "Importer",
            Message = message
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken);
}
