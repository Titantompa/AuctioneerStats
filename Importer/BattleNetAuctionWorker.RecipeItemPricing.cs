using System.Net;
using System.Text.Json;
using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Importer;

public sealed partial class BattleNetAuctionWorker
{
    private static readonly string[] PricingFields = ["purchase_price", "purchase_quantity", "sell_price"];

    private async Task ImportRecipeItemPricingAsync(HttpClient client, HashSet<int> itemIds, CancellationToken token)
    {
        if (itemIds.Count == 0 || !CanRequest)
            return;

        await using var db = await contexts.CreateDbContextAsync(token);
        var scope = db.BattleNetItems.AsNoTracking().Where(item => item.Namespace == CraftingNamespace
            && item.Locale == ItemLocale && itemIds.Contains(item.ItemId));
        var known = await scope.Select(item => item.ItemId).ToListAsync(token);
        var missing = itemIds.Except(known).ToHashSet();
        if (missing.Count > 0)
            await ImportCatalogAsync(client, CraftingRegion, missing, token);

        var checkedIds = await scope.Where(item => item.PricingCheckedUtc > CraftingRefreshCutoff)
            .Select(item => item.ItemId).ToListAsync(token);
        var retries = await CraftingRetryScope(db).Where(row => row.Resource.StartsWith("item/")).ToListAsync(token);
        var dueResources = itemIds.Except(checkedIds).ToDictionary(ItemResource);
        var resolved = retries.Where(row => !dueResources.ContainsKey(row.Resource)).Select(row => row.Resource).ToArray();
        var postponed = retries.Where(row => row.RetryAfterUtc > clock.GetUtcNow().UtcDateTime)
            .Select(row => row.Resource).ToHashSet();
        if (resolved.Length > 0)
            await CraftingRetryScope(db).Where(row => resolved.Contains(row.Resource)).ExecuteDeleteAsync(token);

        var dueIds = dueResources.Where(pair => !postponed.Contains(pair.Key)).Select(pair => pair.Value).ToArray();
        await Parallel.ForEachAsync(dueIds, new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = CraftingRequestLimit
        }, (itemId, ct) => new ValueTask(RefreshRecipeItemAsync(client, itemId, ct)));

        if (dueIds.Length > 0 && CanRequest)
        {
            var detailMedia = await scope.Where(item => dueIds.Contains(item.ItemId) && item.MediaId != null)
                .Select(item => item.ItemId).ToHashSetAsync(token);
            if (detailMedia.Count > 0)
                await ImportCatalogAsync(client, CraftingRegion, detailMedia, token);
        }
    }

    private async Task RefreshRecipeItemAsync(HttpClient client, int itemId, CancellationToken token)
    {
        var resource = ItemResource(itemId);
        BattleNetItem? item = null;
        DateTime? retryAfter = null;
        try
        {
            using var response = await SendCraftingAsync(client, resource, null, token);
            if (response is null)
                return;
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                retryAfter = _nextCraftingCheckUtc;
            }
            else
            {
                response.EnsureSuccessStatusCode();
                await using var body = await response.Content.ReadAsStreamAsync(token);
                using var document = await JsonDocument.ParseAsync(body, cancellationToken: token);
                var data = document.RootElement;
                CheckCraftingId(data, itemId);
                var now = clock.GetUtcNow().UtcDateTime;
                item = ReadItem(new CatalogHit(itemId, data, null, now), CraftingNamespace);
                ReadPricing(item, data, now);
            }
        }
        catch (Exception error) when (IsDownloadFailure(error, token))
        {
            logger.LogWarning("Battle.net item pricing for {ItemId} failed{Reason}.", itemId, FailureSuffix(error));
        }

        await WithCraftingDatabaseAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await CraftingRetryScope(db).Where(row => row.Resource == resource).ExecuteDeleteAsync(token);
            if (item is not null)
                await SaveCatalogItemAsync(db, item, token);
            else
                db.BattleNetCraftingRetries.Add(new()
                {
                    Namespace = CraftingNamespace, Locale = ItemLocale, Resource = resource,
                    AttemptedUtc = clock.GetUtcNow().UtcDateTime, RetryAfterUtc = retryAfter
                });
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return true;
        }, token);
    }

    private static string ItemResource(int id) => FormattableString.Invariant($"item/{id}");

    private static void ReadPricing(BattleNetItem item, JsonElement data, DateTime checkedUtc)
    {
        item.PurchasePriceCopper = PositiveNumber("purchase_price");
        item.PurchaseQuantity = PositiveNumber("purchase_quantity");
        item.SellPriceCopper = PositiveNumber("sell_price");
        item.PricingCheckedUtc = checkedUtc;

        long? PositiveNumber(string field) => data.TryGetProperty(field, out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number > 0
                ? number : null;
    }

    private static Task SaveCatalogItemAsync(AppDbContext db, BattleNetItem item, CancellationToken token) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO BattleNetItems (Namespace, Locale, ItemId, MediaId, Name, ClassId, SubclassId, Quality, BaseItemLevel,
                DownloadedUtc, PurchasePriceCopper, PurchaseQuantity, SellPriceCopper, PricingCheckedUtc)
            VALUES ({item.Namespace}, {item.Locale}, {item.ItemId}, {item.MediaId}, {item.Name}, {item.ClassId}, {item.SubclassId},
                {item.Quality}, {item.BaseItemLevel}, {item.DownloadedUtc}, {item.PurchasePriceCopper}, {item.PurchaseQuantity},
                {item.SellPriceCopper}, {item.PricingCheckedUtc})
            ON CONFLICT (Namespace, Locale, ItemId) DO UPDATE SET
                MediaId = excluded.MediaId, Name = excluded.Name, ClassId = excluded.ClassId, SubclassId = excluded.SubclassId,
                Quality = excluded.Quality, BaseItemLevel = excluded.BaseItemLevel, DownloadedUtc = excluded.DownloadedUtc,
                PurchasePriceCopper = CASE WHEN excluded.PricingCheckedUtc IS NULL
                    THEN BattleNetItems.PurchasePriceCopper ELSE excluded.PurchasePriceCopper END,
                PurchaseQuantity = CASE WHEN excluded.PricingCheckedUtc IS NULL
                    THEN BattleNetItems.PurchaseQuantity ELSE excluded.PurchaseQuantity END,
                SellPriceCopper = CASE WHEN excluded.PricingCheckedUtc IS NULL
                    THEN BattleNetItems.SellPriceCopper ELSE excluded.SellPriceCopper END,
                PricingCheckedUtc = coalesce(excluded.PricingCheckedUtc, BattleNetItems.PricingCheckedUtc)
            WHERE excluded.DownloadedUtc >= BattleNetItems.DownloadedUtc
            """, token);
}
