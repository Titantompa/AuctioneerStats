using System.Text.Json;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Importer;

public sealed partial class BattleNetAuctionWorker
{
    private async Task ImportClassesAsync(HttpClient client, string region, CancellationToken token)
    {
        if (!CanRequest)
            return;

        var ns = $"static-forever-{region}";
        await using var db = await contexts.CreateDbContextAsync(token);
        var cutoff = clock.GetUtcNow().UtcDateTime - Retention;
        var regional = db.BattleNetItemClasses.Where(c => c.Namespace == ns && c.Locale == ItemLocale);
        var classes = await regional.Where(c => c.DownloadedUtc > cutoff).ToListAsync(token);
        if (classes.Count == 0)
        {
            try
            {
                var index = await DownloadAsync("index");
                var downloaded = clock.GetUtcNow().UtcDateTime;
                classes = Entries(index, "item_classes").Select(c => new BattleNetItemClass
                {
                    Namespace = ns, Locale = ItemLocale, ClassId = Number(c, "id"),
                    Name = Text(c, "name"), DownloadedUtc = downloaded
                }).DistinctBy(c => c.ClassId).ToList();
                if (classes.Count == 0)
                    throw new JsonException("Empty Battle.net item class index.");
            }
            catch (Exception error) when (IsDownloadFailure(error, token))
            {
                logger.LogWarning("Battle.net item class index failed for {Namespace}{Reason}.", ns, FailureSuffix(error));
                return;
            }

            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await regional.Where(c => c.DownloadedUtc <= cutoff).ExecuteDeleteAsync(token);
            db.BattleNetItemClasses.AddRange(classes);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }

        foreach (var category in classes.Where(c => !c.SubclassesLoaded))
        {
            if (!CanRequest)
                break;

            try
            {
                var detail = await DownloadAsync(category.ClassId.ToString());
                if (Number(detail, "id") != category.ClassId)
                    throw new JsonException("Battle.net returned a different item class.");

                var labels = Entries(detail, "item_subclasses").Select(s => new BattleNetItemSubclass
                {
                    SubclassId = SubclassId(s), Name = Text(s, "name")
                }).DistinctBy(s => s.SubclassId).ToArray();
                category.Subclasses.AddRange(labels);
                category.SubclassesLoaded = true;
            }
            catch (Exception error) when (IsDownloadFailure(error, token))
            {
                logger.LogWarning("Battle.net item class {ClassId} failed for {Namespace}{Reason}.",
                    category.ClassId, ns, FailureSuffix(error));
            }
        }
        await db.SaveChangesAsync(token);

        async Task<JsonElement> DownloadAsync(string resource)
        {
            await Task.Delay(CatalogRequestSpacing, token);
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://{region}.api.blizzard.com/data/wow/item-class/{resource}?namespace={ns}&locale={ItemLocale}");
            using var response = await SendAsync(client, request, token);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
            return document.RootElement.Clone();
        }
    }

    private static JsonElement.ArrayEnumerator Entries(JsonElement root, string field) =>
        Property(root, field) is { ValueKind: JsonValueKind.Array } array
            ? array.EnumerateArray()
            : throw new JsonException($"Invalid Battle.net {field} list.");

    // Forever represents subclass -1 as uint.MaxValue in the class index details.
    private static int SubclassId(JsonElement entry) =>
        Property(entry, "id") is { ValueKind: JsonValueKind.Number } id && id.TryGetUInt32(out var value)
            && value == uint.MaxValue ? -1 : Number(entry, "id");
}
