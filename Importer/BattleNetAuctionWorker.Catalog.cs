using System.Text.Json;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Importer;

public sealed partial class BattleNetAuctionWorker
{
    private const string ItemLocale = "en_GB";
    private const string ItemMediaType = "item";
    private const int CatalogBatchSize = 50;
    private static readonly TimeSpan CatalogRequestSpacing = TimeSpan.FromMilliseconds(200);

    private async Task ImportCatalogAsync(
        HttpClient client, string region, HashSet<int> itemIds, CancellationToken cancellationToken)
    {
        if (!CanRequest)
        {
            return;
        }

        var itemNamespace = $"static-forever-{region}";
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var cutoff = clock.GetUtcNow().UtcDateTime - Retention;
        var savedItems = await db.BattleNetItems
            .Where(item => item.Namespace == itemNamespace && item.Locale == ItemLocale
                && item.DownloadedUtc > cutoff && itemIds.Contains(item.ItemId))
            .Select(item => new { item.ItemId, item.MediaId }).ToListAsync(cancellationToken);
        var savedMedia = db.BattleNetMedia.Where(media => media.Namespace == itemNamespace && media.Locale == ItemLocale
            && media.MediaType == ItemMediaType && media.DownloadedUtc > cutoff && media.IconUrl != null && media.IconUrl != "");
        var knownMediaIds = savedItems.Select(item => item.MediaId).OfType<long>().Distinct().ToArray();
        var cachedKnownMediaIds = await savedMedia.Where(media => knownMediaIds.Contains(media.MediaId))
            .Select(media => media.MediaId).ToListAsync(cancellationToken);
        var itemDownload = DownloadItemsAsync(client, region, itemNamespace,
            itemIds.Except(savedItems.Where(item => item.MediaId.HasValue).Select(item => item.ItemId)), cancellationToken);
        var mediaDownload = DownloadMediaAsync(client, region, itemNamespace, knownMediaIds.Except(cachedKnownMediaIds), cancellationToken);
        await Task.WhenAll(itemDownload, mediaDownload);
        var items = await itemDownload;
        var newMediaIds = items.Select(item => item.MediaId).OfType<long>().Except(knownMediaIds).ToArray();
        var cachedNewMediaIds = await savedMedia.Where(media => newMediaIds.Contains(media.MediaId))
            .Select(media => media.MediaId).ToListAsync(cancellationToken);
        var additionalMedia = await DownloadMediaAsync(client, region, itemNamespace,
            newMediaIds.Except(cachedNewMediaIds), cancellationToken);
        var icons = await mediaDownload;
        icons.AddRange(additionalMedia);

        if (items.Count == 0 && icons.Count == 0)
        {
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var item in items)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO BattleNetItems (Namespace, Locale, ItemId, MediaId, Name, ClassId, SubclassId, Quality, BaseItemLevel, DownloadedUtc)
                VALUES ({item.Namespace}, {item.Locale}, {item.ItemId}, {item.MediaId}, {item.Name}, {item.ClassId}, {item.SubclassId},
                        {item.Quality}, {item.BaseItemLevel}, {item.DownloadedUtc})
                ON CONFLICT (Namespace, Locale, ItemId) DO UPDATE SET
                    MediaId = excluded.MediaId, Name = excluded.Name, ClassId = excluded.ClassId, SubclassId = excluded.SubclassId,
                    Quality = excluded.Quality, BaseItemLevel = excluded.BaseItemLevel, DownloadedUtc = excluded.DownloadedUtc
                WHERE excluded.DownloadedUtc >= BattleNetItems.DownloadedUtc
                """, cancellationToken);
        }

        foreach (var icon in icons)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO BattleNetMedia (Namespace, Locale, MediaType, MediaId, IconUrl, DownloadedUtc)
                VALUES ({itemNamespace}, {ItemLocale}, {ItemMediaType}, {icon.Id}, {icon.Url}, {icon.DownloadedUtc})
                ON CONFLICT (Namespace, Locale, MediaType, MediaId) DO UPDATE SET
                    IconUrl = excluded.IconUrl, DownloadedUtc = excluded.DownloadedUtc
                WHERE excluded.DownloadedUtc >= BattleNetMedia.DownloadedUtc
                """, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<List<BattleNetItem>> DownloadItemsAsync(
        HttpClient client, string region, string itemNamespace, IEnumerable<int> itemIds, CancellationToken cancellationToken)
    {
        var downloaded = new List<BattleNetItem>();
        foreach (var ids in itemIds.Order().Select(id => (long)id).Chunk(CatalogBatchSize))
        {
            if (!CanRequest)
            {
                break;
            }

            var filter = string.Join("||", ids);
            try
            {
                var hits = await SearchCatalogAsync(client, region, itemNamespace, "item", ids, filter, cancellationToken);
                if (hits is null)
                {
                    break;
                }

                var items = hits.Select(hit => ReadItem(hit, itemNamespace)).ToArray();
                downloaded.AddRange(items);
                foreach (var missingId in ids.Except(items.Select(item => (long)item.ItemId)))
                {
                    logger.LogWarning("Battle.net item search omitted item {ItemId} in {Namespace}/{Locale}.",
                        missingId, itemNamespace, ItemLocale);
                }
            }
            catch (Exception error) when (IsDownloadFailure(error, cancellationToken))
            {
                LogCatalogFailure("item", itemNamespace, filter, error);
            }
        }

        return downloaded;
    }

    private async Task<List<MediaIcon>> DownloadMediaAsync(
        HttpClient client, string region, string itemNamespace, IEnumerable<long> mediaIds, CancellationToken cancellationToken)
    {
        var downloaded = new List<MediaIcon>();
        foreach (var batch in mediaIds.Order().Chunk(CatalogBatchSize))
        {
            if (!CanRequest)
            {
                break;
            }

            var filter = string.Join("||", batch);
            try
            {
                var hits = await SearchCatalogAsync(client, region, itemNamespace, "media", batch, filter, cancellationToken);
                if (hits is not null)
                {
                    downloaded.AddRange(hits.Select(ReadIcon).OfType<MediaIcon>().ToArray());
                }
            }
            catch (Exception error) when (IsDownloadFailure(error, cancellationToken))
            {
                LogCatalogFailure("media", itemNamespace, filter, error);
            }
        }

        return downloaded;
    }

    private async Task<List<CatalogHit>?> SearchCatalogAsync(
        HttpClient client, string region, string itemNamespace, string endpoint, long[] ids, string filter,
        CancellationToken cancellationToken)
    {
        var mediaSearch = endpoint == "media";
        var requested = ids.ToHashSet();
        var pageSize = requested.Count;
        var tags = mediaSearch ? $"&tags={ItemMediaType}" : "";
        var hits = new List<CatalogHit>();
        var pageCount = 1;
        for (var page = 1; page <= pageCount; page++)
        {
            // Each of the two search streams makes at most five requests per second.
            await Task.Delay(CatalogRequestSpacing, cancellationToken);
            if (!CanRequest)
            {
                return null;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://{region}.api.blizzard.com/data/wow/search/{endpoint}?namespace={itemNamespace}&locale={ItemLocale}"
                + $"{tags}&id={Uri.EscapeDataString(filter)}&_pageSize={pageSize}&_page={page}");
            using var response = await SendAsync(client, request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var downloadedUtc = clock.GetUtcNow().UtcDateTime;
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = document.RootElement;
            pageCount = Number(root, "pageCount");
            var results = Property(root, "results");
            if (results.ValueKind != JsonValueKind.Array || pageCount < 0 || (pageCount == 0 && results.GetArrayLength() > 0))
            {
                throw new JsonException("Invalid Battle.net catalog search page.");
            }

            foreach (var result in results.EnumerateArray())
            {
                var data = Property(result, "data");
                var id = CatalogId(data, "id");
                if (requested.Contains(id))
                {
                    var href = mediaSearch ? Text(Property(result, "key"), "href") : null;
                    hits.Add(new CatalogHit(id, data.Clone(), href, downloadedUtc));
                }
            }
        }

        return hits;
    }

    private static BattleNetItem ReadItem(CatalogHit hit, string itemNamespace)
    {
        var name = Property(hit.Data, "name");
        return new BattleNetItem
        {
            Namespace = itemNamespace,
            Locale = ItemLocale,
            ItemId = checked((int)hit.Id),
            MediaId = hit.Data.TryGetProperty("media", out var media) && media.ValueKind == JsonValueKind.Object
                && media.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number
                && id.TryGetUInt32(out var mediaId) && mediaId > 0 ? mediaId : null,
            Name = name.ValueKind == JsonValueKind.String ? Text(hit.Data, "name") : Text(name, ItemLocale),
            ClassId = Number(Property(hit.Data, "item_class"), "id"),
            SubclassId = Number(Property(hit.Data, "item_subclass"), "id"),
            Quality = Text(Property(hit.Data, "quality"), "type"),
            BaseItemLevel = Number(hit.Data, "level"),
            DownloadedUtc = hit.DownloadedUtc
        };
    }

    private static MediaIcon? ReadIcon(CatalogHit hit)
    {
        // The media index also returns spells and achievements that share numeric item IDs.
        if (!Uri.TryCreate(hit.Href, UriKind.Absolute, out var resource) || resource.AbsolutePath != $"/data/wow/media/item/{hit.Id}")
        {
            return null;
        }

        var assets = Property(hit.Data, "assets");
        if (assets.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Invalid Battle.net item media assets.");
        }

        foreach (var asset in assets.EnumerateArray())
        {
            if (Text(asset, "key") == "icon" && Property(asset, "value") is { ValueKind: JsonValueKind.String } value
                && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var iconUri) && iconUri.Scheme == Uri.UriSchemeHttps)
            {
                return new MediaIcon(hit.Id, iconUri.AbsoluteUri, hit.DownloadedUtc);
            }
        }

        return null;
    }

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var property)
            ? property
            : throw new JsonException($"Battle.net catalog response omitted {name}.");

    private static int Number(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.Number } property && property.TryGetInt32(out var number)
            ? number
            : throw new JsonException($"Invalid numeric value for {name} in the Battle.net catalog response.");

    private static long CatalogId(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.Number } property && property.TryGetUInt32(out var id)
            ? id
            : throw new JsonException($"Invalid catalog ID for {name} in the Battle.net catalog response.");

    private static string Text(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } property && property.GetString() is { Length: > 0 } text
            ? text
            : throw new JsonException($"Invalid text for {name} in the Battle.net catalog response.");

    private void LogCatalogFailure(string endpoint, string itemNamespace, string filter, Exception error) =>
        logger.LogWarning("Battle.net {Endpoint} search for {Namespace}/{Locale} with filter {Filter} failed{Reason}.",
            endpoint, itemNamespace, ItemLocale, filter, FailureSuffix(error));

    private sealed record CatalogHit(long Id, JsonElement Data, string? Href, DateTime DownloadedUtc);
    private sealed record MediaIcon(long Id, string Url, DateTime DownloadedUtc);
}
