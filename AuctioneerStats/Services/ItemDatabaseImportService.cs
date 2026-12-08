using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualBasic.FileIO;

namespace AuctioneerStats.Services;

public sealed class ItemDatabaseImportService(
    IDbContextFactory<AppDbContext> contextFactory,
    IHttpClientFactory httpClientFactory,
    ILogger<ItemDatabaseImportService> logger) : IDisposable
{
    private const string CatalogUrl = "https://gblaku.github.io/wow-forever-kb/api/items.csv";
    private const string InsertItemsSql = """INSERT INTO "ItemData" ("ItemId", "Name", "Class", "SubClass") VALUES""";
    private static readonly string[] RequiredColumns = ["id", "name", "item_class", "subclass"];
    private readonly SemaphoreSlim importGate = new(1, 1);

    public async Task<ItemDatabaseImportResult> ImportAsync(CancellationToken cancellationToken = default)
    {
        await importGate.WaitAsync(cancellationToken);
        try
        {
            return await ImportCurrentAsync(cancellationToken);
        }
        finally
        {
            importGate.Release();
        }
    }

    private async Task<ItemDatabaseImportResult> ImportCurrentAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var current = await context.ImportedItemDatabases.AsNoTracking().SingleOrDefaultAsync(cancellationToken);

        using var client = httpClientFactory.CreateClient(nameof(ItemDatabaseImportService));
        using var request = new HttpRequestMessage(HttpMethod.Get, CatalogUrl);
        if (current?.Etag is { } etag)
        {
            request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(etag));
        }

        var downloadStarted = Stopwatch.GetTimestamp();
        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return new(ItemDatabaseImportStatus.NotModified, current?.NumItems);
        }

        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new HttpRequestException($"The item catalog returned HTTP {(int)response.StatusCode}.",
                inner: null, response.StatusCode);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var validationStarted = Stopwatch.GetTimestamp();
        var fingerprint = Convert.ToHexString(SHA256.HashData(bytes));
        var responseEtag = response.Headers.ETag?.ToString();
        var validatorChanged = current?.Fingerprint == fingerprint && responseEtag is not null &&
            responseEtag != current.Etag;
        var items = validatorChanged ? null : ReadItems(bytes, cancellationToken);
        var numItems = items?.Count ?? current!.NumItems;

        var transactionStarted = Stopwatch.GetTimestamp();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (items is not null)
        {
            var deleteStarted = Stopwatch.GetTimestamp();
            await context.ItemData.ExecuteDeleteAsync(cancellationToken);
            var insertStarted = Stopwatch.GetTimestamp();
            await SqliteBatchInsert.ExecuteAsync(context, InsertItemsSql, 4, items,
                item => [item.ItemId, item.Name, item.Class, item.SubClass], cancellationToken);

            var relinkStarted = Stopwatch.GetTimestamp();
            await context.AuctionEntries
                .Where(entry => context.ItemData.Any(item => item.ItemId == entry.ItemId))
                .ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.ItemDataId, entry => entry.ItemId),
                    cancellationToken);
            logger.LogInformation(
                "Processed {ItemCount} catalog rows. Download {DownloadMs:F0} ms, validation {ValidationMs:F0} ms, " +
                "begin transaction {BeginTransactionMs:F0} ms, delete {DeleteMs:F0} ms, " +
                "insert {InsertMs:F0} ms, relink {RelinkMs:F0} ms.",
                numItems, Stopwatch.GetElapsedTime(downloadStarted, validationStarted).TotalMilliseconds,
                Stopwatch.GetElapsedTime(validationStarted, transactionStarted).TotalMilliseconds,
                Stopwatch.GetElapsedTime(transactionStarted, deleteStarted).TotalMilliseconds,
                Stopwatch.GetElapsedTime(deleteStarted, insertStarted).TotalMilliseconds,
                Stopwatch.GetElapsedTime(insertStarted, relinkStarted).TotalMilliseconds,
                Stopwatch.GetElapsedTime(relinkStarted).TotalMilliseconds);
        }

        await context.ImportedItemDatabases.ExecuteDeleteAsync(cancellationToken);
        context.ImportedItemDatabases.Add(new ImportedItemDatabase
        {
            Fingerprint = fingerprint,
            Etag = responseEtag,
            Timestamp = DateTime.UtcNow,
            NumItems = numItems
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(validatorChanged ? ItemDatabaseImportStatus.ValidatorUpdated : ItemDatabaseImportStatus.Imported,
            numItems);
    }

    private List<ItemData> ReadItems(byte[] bytes, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new StreamReader(stream);
        using var header = OpenCsv(new StringReader(reader.ReadLine() ?? ""));

        string[] headers;
        try
        {
            headers = header.ReadFields() ?? [];
        }
        catch (MalformedLineException exception)
        {
            throw new InvalidDataException("The item catalog CSV header is malformed.", exception);
        }

        var positions = RequiredColumns.Select(column => Array.IndexOf(headers, column)).ToArray();
        var missing = RequiredColumns.Where((_, index) => positions[index] < 0).ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidDataException($"Missing required CSV columns: {string.Join(", ", missing)}.");
        }

        var lastRequiredPosition = positions.Max();
        var ids = new HashSet<int>();
        var items = new List<ItemData>();
        using var csv = OpenCsv(reader);
        while (!csv.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[]? fields;
            try
            {
                fields = csv.ReadFields();
            }
            catch (MalformedLineException)
            {
                continue;
            }

            if (fields is null || fields.Length <= positions[0] ||
                !int.TryParse(fields[positions[0]], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                continue;
            }

            if (!ids.Add(id))
            {
                throw new InvalidDataException($"The item catalog CSV repeats item ID {id}.");
            }

            if (fields.Length <= lastRequiredPosition || string.IsNullOrWhiteSpace(fields[positions[1]]))
            {
                continue;
            }

            var itemClass = fields[positions[2]];
            var subClass = fields[positions[3]];
            LogBlankCategory(id, "item_class", itemClass);
            LogBlankCategory(id, "subclass", subClass);
            items.Add(new ItemData { ItemId = id, Name = fields[positions[1]], Class = itemClass, SubClass = subClass });
        }

        if (items.Count == 0)
        {
            throw new InvalidDataException("The item catalog CSV contains no valid items.");
        }

        return items;
    }

    private static TextFieldParser OpenCsv(TextReader reader)
    {
        var csv = new TextFieldParser(reader) { TrimWhiteSpace = false };
        csv.SetDelimiters(",");
        return csv;
    }

    private void LogBlankCategory(int itemId, string column, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            logger.LogError("Item {ItemId} has a blank {Column} column.", itemId, column);
        }
    }

    public void Dispose() => importGate.Dispose();
}

public enum ItemDatabaseImportStatus
{
    Imported,
    NotModified,
    ValidatorUpdated
}

public sealed record ItemDatabaseImportResult(ItemDatabaseImportStatus Status, int? NumItems);
