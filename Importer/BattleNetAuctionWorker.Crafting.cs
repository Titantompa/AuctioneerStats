using System.Linq.Expressions;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Importer;

public sealed partial class BattleNetAuctionWorker
{
    private const string CraftingRegion = "eu";
    private const string CraftingNamespace = "static-forever-" + CraftingRegion;
    private const string ProfessionIndexResource = "profession/index";
    private const int CraftingRequestLimit = 10;
    private static readonly TimeSpan CraftingCheckInterval = TimeSpan.FromDays(7);
    private static readonly TimeSpan CraftingRequestSpacing = TimeSpan.FromSeconds(1d / CraftingRequestLimit);
    private readonly SemaphoreSlim _craftingRequestStarts = new(1);
    private readonly SemaphoreSlim _craftingDatabase = new(1);
    private readonly HashSet<string> _checkedCraftingDiscovery = new(StringComparer.Ordinal);
    private long? _lastCraftingRequestStart;
    private bool _craftingDiscoveryPending = true;
    private bool _craftingRetriesPending;
    private DateTime _nextCraftingCheckUtc;

    private async Task ImportCraftingAsync(HttpClient client, CancellationToken token)
    {
        var refreshDiscovery = _craftingDiscoveryPending;
        if (!CanRequest || !refreshDiscovery && !_craftingRetriesPending)
            return;

        await RefreshCraftingResourceAsync(client, ProfessionIndexResource,
            (BattleNetProfessionIndex _) => true, ReadProfessionIndex, token, refreshDiscovery,
            ReconcileProfessionsAsync);

        await using var db = await contexts.CreateDbContextAsync(token);
        var index = await CraftingScope<BattleNetProfessionIndex>(db).SingleOrDefaultAsync(token);
        foreach (var professionId in index?.ProfessionIds ?? [])
        {
            if (!CanRequest)
                return;

            await RefreshCraftingResourceAsync(client, ProfessionResource(professionId),
                (BattleNetProfession row) => row.ProfessionId == professionId,
                body => ReadProfession(body, professionId), token, refreshDiscovery, ReconcileSkillTiersAsync);

            var profession = await CraftingScope<BattleNetProfession>(db).Include(row => row.SkillTiers)
                .SingleOrDefaultAsync(row => row.ProfessionId == professionId, token);
            if (profession is null)
                continue;

            foreach (var tier in profession.SkillTiers)
            {
                if (!CanRequest)
                    return;

                await RefreshCraftingResourceAsync(client, TierResource(professionId, tier.SkillTierId),
                    (BattleNetSkillTier row) => row.ProfessionId == professionId && row.SkillTierId == tier.SkillTierId,
                    body => ReadSkillTier(body, professionId, tier.SkillTierId), token,
                    refreshDiscovery, (context, _, ct) => PruneOrphanedRecipesAsync(context, ct));
            }
        }

        var recipeIds = await db.BattleNetSkillTierRecipes
            .Where(row => row.Namespace == CraftingNamespace && row.Locale == ItemLocale)
            .Select(row => row.RecipeId).Distinct().OrderBy(id => id).ToListAsync(token);
        var savedRecipeIds = await CraftingScope<BattleNetRecipe>(db).Where(row => row.DownloadedUtc > CraftingRefreshCutoff)
            .Select(row => row.RecipeId).ToHashSetAsync(token);
        var retries = await CraftingRetryScope(db).ToDictionaryAsync(row => row.Resource, token);
        var now = clock.GetUtcNow().UtcDateTime;
        var dueIds = recipeIds.Where(id =>
            retries.TryGetValue(RecipeResource(id), out var retry)
                ? retry.RetryAfterUtc is null || retry.RetryAfterUtc <= now
                : !savedRecipeIds.Contains(id));
        var pendingDefinitions = new ConcurrentBag<(BattleNetRecipe Recipe, Func<CancellationToken, Task> Save)>();
        await Parallel.ForEachAsync(dueIds, new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = CraftingRequestLimit
        }, async (recipeId, ct) =>
        {
            await RefreshCraftingResourceAsync(client, RecipeResource(recipeId),
                (BattleNetRecipe row) => row.RecipeId == recipeId,
                body => ReadRecipe(body, recipeId), ct, recipeId: recipeId,
                deferRecipe: (recipe, save) => pendingDefinitions.Add((recipe, save)));
        });

        var recipeItemIds = await CraftingScope<BattleNetRecipe>(db).SelectMany(recipe => recipe.Items)
            .Select(item => item.ItemId).Distinct().ToListAsync(token);
        var candidateIds = recipeItemIds.Concat(pendingDefinitions.SelectMany(entry => entry.Recipe.Items)
            .Select(item => item.ItemId)).ToHashSet();
        await ImportRecipeItemPricingAsync(client, candidateIds, token);
        foreach (var entry in pendingDefinitions)
            await entry.Save(token);

        _craftingDiscoveryPending = !CanRequest;
        _craftingRetriesPending = await CraftingRetryScope(db).AnyAsync(row => row.RetryAfterUtc == null, token);
    }

    private DateTime CraftingRefreshCutoff => _nextCraftingCheckUtc + DownloadedDataRetention.CleanupInterval - Retention;

    private async Task RefreshCraftingResourceAsync<T>(
        HttpClient client, string resource, Expression<Func<T, bool>> identity,
        Func<JsonElement, T?> read, CancellationToken token, bool check = false,
        Func<AppDbContext, T, CancellationToken, Task>? reconcile = null, int? recipeId = null,
        Action<BattleNetRecipe, Func<CancellationToken, Task>>? deferRecipe = null)
        where T : class, IBattleNetCraftingDownload
    {
        if (!CanRequest)
            return;

        var (saved, retry) = await WithCraftingDatabaseAsync(async db =>
        {
            return (await CraftingScope<T>(db).SingleOrDefaultAsync(identity, token),
                await CraftingRetryScope(db).SingleOrDefaultAsync(row => row.Resource == resource, token));
        }, token);
        var due = saved is null || saved.DownloadedUtc <= CraftingRefreshCutoff;
        var discoveryDue = check && !_checkedCraftingDiscovery.Contains(resource);
        if (retry?.RetryAfterUtc > clock.GetUtcNow().UtcDateTime || !discoveryDue && !due && retry is null)
            return;

        T? downloaded;
        DateTime? retryAfter = null;
        var replace = true;
        try
        {
            using var conditional = await SendCraftingAsync(client, resource, saved?.LastModifiedUtc, token);
            if (conditional is null)
                return;

            var revalidated = conditional.StatusCode == HttpStatusCode.NotModified && saved?.LastModifiedUtc is not null;
            if (revalidated && !due && await KeepRevalidatedAsync())
            {
                if (check)
                    _checkedCraftingDiscovery.Add(resource);
                return;
            }

            using var full = revalidated ? await SendCraftingAsync(client, resource, null, token) : null;
            if (revalidated && full is null)
                return;

            var response = full ?? conditional;
            if (response.StatusCode == HttpStatusCode.NotModified)
                throw new JsonException("Battle.net returned HTTP 304 for an unconditional crafting request.");

            if (recipeId.HasValue && response.StatusCode == HttpStatusCode.NotFound)
            {
                downloaded = null;
            }
            else
            {
                response.EnsureSuccessStatusCode();
                await using var body = await response.Content.ReadAsStreamAsync(token);
                using var document = await JsonDocument.ParseAsync(body, cancellationToken: token);
                downloaded = read(document.RootElement);
                if (downloaded is null)
                {
                    retryAfter = _nextCraftingCheckUtc;
                }
                else
                {
                    downloaded.Namespace = CraftingNamespace;
                    downloaded.Locale = ItemLocale;
                    downloaded.DownloadedUtc = clock.GetUtcNow().UtcDateTime;
                    downloaded.LastModifiedUtc = response.Content.Headers.LastModified?.UtcDateTime;
                }
            }
        }
        catch (Exception error) when (IsDownloadFailure(error, token))
        {
            logger.LogWarning("Battle.net crafting resource {Resource} failed{Reason}.", resource, FailureSuffix(error));
            downloaded = null;
            replace = false;
        }

        if (downloaded is BattleNetRecipe pending && deferRecipe is not null)
            deferRecipe(pending, SaveAsync);
        else
            await SaveAsync(token);
        if (check)
            _checkedCraftingDiscovery.Add(resource);

        Task SaveAsync(CancellationToken saveToken) => WithCraftingDatabaseAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(saveToken);
            if (recipeId is { } id && !await db.BattleNetSkillTierRecipes.AnyAsync(row =>
                row.Namespace == CraftingNamespace && row.Locale == ItemLocale && row.RecipeId == id, saveToken))
                return false; // Cleanup may have removed the last membership during the request.

            if (downloaded is BattleNetRecipe recipe)
            {
                var itemIds = recipe.Items.Select(item => item.ItemId).Distinct().ToArray();
                var knownCount = await db.BattleNetItems.CountAsync(item => item.Namespace == recipe.Namespace
                    && item.Locale == recipe.Locale && itemIds.Contains(item.ItemId), saveToken);
                if (knownCount != itemIds.Length)
                {
                    downloaded = null;
                    var itemResources = itemIds.Select(ItemResource).ToArray();
                    var transientItemFailure = await CraftingRetryScope(db).AnyAsync(row => row.RetryAfterUtc == null
                        && itemResources.Contains(row.Resource), saveToken);
                    retryAfter = CanRequest && !transientItemFailure ? _nextCraftingCheckUtc : null;
                }
            }

            if (replace)
                await CraftingScope<T>(db).Where(identity).ExecuteDeleteAsync(saveToken);

            var pending = CraftingRetryScope(db).Where(row => row.Resource == resource);
            await pending.ExecuteDeleteAsync(saveToken);
            if (downloaded is null)
            {
                db.BattleNetCraftingRetries.Add(new BattleNetCraftingRetry
                {
                    Namespace = CraftingNamespace, Locale = ItemLocale, Resource = resource,
                    AttemptedUtc = clock.GetUtcNow().UtcDateTime, RetryAfterUtc = retryAfter
                });
            }
            else
            {
                db.Add(downloaded);
            }

            await db.SaveChangesAsync(saveToken);
            if (downloaded is not null && reconcile is not null)
                await reconcile(db, downloaded, saveToken);

            await transaction.CommitAsync(saveToken);
            return true;
        }, saveToken);

        Task<bool> KeepRevalidatedAsync() => WithCraftingDatabaseAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            if (!await CraftingScope<T>(db).AnyAsync(identity, token))
                return false;

            await CraftingRetryScope(db).Where(row => row.Resource == resource).ExecuteDeleteAsync(token);
            await transaction.CommitAsync(token);
            return true;
        }, token);
    }

    private async Task<HttpResponseMessage?> SendCraftingAsync(
        HttpClient client, string resource, DateTime? lastModified, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://{CraftingRegion}.api.blizzard.com/data/wow/{resource}?namespace={CraftingNamespace}&locale={ItemLocale}");
        request.Headers.IfModifiedSince = lastModified;
        Task<HttpResponseMessage> response;
        await _craftingRequestStarts.WaitAsync(token);
        try
        {
            if (_lastCraftingRequestStart is { } last)
            {
                var elapsed = TimeProvider.System.GetElapsedTime(last);
                while (CanRequest && elapsed < CraftingRequestSpacing)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling((CraftingRequestSpacing - elapsed).TotalMilliseconds)), token);
                    elapsed = TimeProvider.System.GetElapsedTime(last);
                }
            }

            if (!CanRequest)
                return null;

            response = SendAsync(client, request, token);
            _lastCraftingRequestStart = TimeProvider.System.GetTimestamp();
        }
        finally
        {
            _craftingRequestStarts.Release();
        }
        return await response;
    }

    private async Task<T> WithCraftingDatabaseAsync<T>(Func<AppDbContext, Task<T>> action, CancellationToken token)
    {
        await _craftingDatabase.WaitAsync(token);
        try
        {
            await using var db = await contexts.CreateDbContextAsync(token);
            return await action(db);
        }
        finally
        {
            _craftingDatabase.Release();
        }
    }

    private static IQueryable<T> CraftingScope<T>(AppDbContext db) where T : class, IBattleNetCraftingDownload =>
        db.Set<T>().AsNoTracking().Where(row => row.Namespace == CraftingNamespace && row.Locale == ItemLocale);

    private static IQueryable<BattleNetCraftingRetry> CraftingRetryScope(AppDbContext db) =>
        db.BattleNetCraftingRetries.AsNoTracking().Where(row => row.Namespace == CraftingNamespace && row.Locale == ItemLocale);

    private static async Task ReconcileProfessionsAsync(AppDbContext db, BattleNetProfessionIndex index, CancellationToken token)
    {
        await CraftingScope<BattleNetProfession>(db).Where(row => !index.ProfessionIds.Contains(row.ProfessionId))
            .ExecuteDeleteAsync(token);
        await CraftingScope<BattleNetSkillTier>(db).Where(row => !index.ProfessionIds.Contains(row.ProfessionId))
            .ExecuteDeleteAsync(token);

        var savedResources = await CraftingRetryScope(db)
            .Where(row => row.Resource.StartsWith("profession/") && row.Resource != ProfessionIndexResource)
            .Select(row => row.Resource).ToListAsync(token);
        var professions = index.ProfessionIds.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ToHashSet(StringComparer.Ordinal);
        var removedResources = savedResources.Where(resource =>
            !professions.Contains(resource.Split('/', 3)[1])).ToArray();
        await CraftingRetryScope(db).Where(row => removedResources.Contains(row.Resource)).ExecuteDeleteAsync(token);
        await PruneOrphanedRecipesAsync(db, token);
    }

    private static async Task ReconcileSkillTiersAsync(AppDbContext db, BattleNetProfession profession, CancellationToken token)
    {
        var ids = profession.SkillTiers.Select(tier => tier.SkillTierId).ToArray();
        await CraftingScope<BattleNetSkillTier>(db)
            .Where(row => row.ProfessionId == profession.ProfessionId && !ids.Contains(row.SkillTierId))
            .ExecuteDeleteAsync(token);

        var prefix = ProfessionResource(profession.ProfessionId) + "/skill-tier/";
        var listedResources = ids.Select(id => TierResource(profession.ProfessionId, id)).ToArray();
        await CraftingRetryScope(db).Where(row => row.Resource.StartsWith(prefix) && !listedResources.Contains(row.Resource))
            .ExecuteDeleteAsync(token);
        await PruneOrphanedRecipesAsync(db, token);
    }

    private static async Task PruneOrphanedRecipesAsync(AppDbContext db, CancellationToken token)
    {
        var memberships = db.BattleNetSkillTierRecipes.Where(row => row.Namespace == CraftingNamespace && row.Locale == ItemLocale);
        await CraftingScope<BattleNetRecipe>(db).Where(recipe => !memberships.Any(row => row.RecipeId == recipe.RecipeId))
            .ExecuteDeleteAsync(token);
        await CraftingRetryScope(db).Where(retry => retry.Resource.StartsWith("recipe/")
            && !memberships.Any(row => "recipe/" + row.RecipeId == retry.Resource)).ExecuteDeleteAsync(token);
    }

    private static string ProfessionResource(int id) => FormattableString.Invariant($"profession/{id}");
    private static string TierResource(int professionId, int id) => FormattableString.Invariant($"profession/{professionId}/skill-tier/{id}");
    private static string RecipeResource(int id) => FormattableString.Invariant($"recipe/{id}");
}
