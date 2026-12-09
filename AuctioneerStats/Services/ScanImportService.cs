using System.Security.Cryptography;
using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using AuctioneerStats.Models;
using AuctioneerStats.Services.Models;
using Microsoft.EntityFrameworkCore;

namespace AuctioneerStats.Services;

public interface IScanImportService
{
    Task<ImportResult> ImportFileAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default,
        Func<ScanImportProgress, Task>? reportProgress = null);
}

public sealed class ScanImportService(
    IDbContextFactory<AppDbContext> contextFactory,
    IAuctioneerParser parser,
    ILogger<ScanImportService> logger) : IScanImportService
{
    private const int BatchSize = 2_000;
    private const int UploadBufferSize = 80 * 1024;
    private const string InsertAuctionsSql = """
        INSERT INTO "AuctionEntries" (
            "FactionId", "ImportedFileId", "ItemId", "ItemDataId", "ItemLevel", "ItemType", "ItemSubType",
            "ItemName", "Quantity", "Price", "BuyoutPrice", "ScannedTimestamp", "LastScannedTimestamp", "SellerName"
        ) VALUES
        """;

    public async Task<ImportResult> ImportFileAsync(Stream fileStream, string fileName,
        CancellationToken cancellationToken = default, Func<ScanImportProgress, Task>? reportProgress = null)
    {
        ArgumentNullException.ThrowIfNull(fileStream);
        ArgumentNullException.ThrowIfNull(fileName);

        var file = new ImportedFile { OriginalFileName = fileName, ImportedAt = DateTime.UtcNow };
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            ParsedScan scan;
            await using (var upload = OpenUploadBuffer())
            {
                var buffer = new byte[UploadBufferSize];
                int bytesRead;
                while ((bytesRead = await fileStream.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
                {
                    hash.AppendData(buffer, 0, bytesRead);
                    file.FileSizeBytes += bytesRead;
                    await upload.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                    if (reportProgress is not null)
                    {
                        await reportProgress(new(ScanImportPhase.Uploading, file.FileSizeBytes));
                    }
                }

                file.FileHash = Convert.ToHexString(hash.GetHashAndReset());
                var duplicate = await FindDuplicateAsync(context, file.FileHash, cancellationToken);
                if (duplicate is not null)
                {
                    return new ImportResult(ImportStatus.Duplicate, 0, duplicate);
                }

                upload.Position = 0;
                if (reportProgress is not null)
                {
                    await reportProgress(new(ScanImportPhase.Parsing));
                }

                scan = await parser.ParseAsync(upload, cancellationToken);
                file.FileVersion = scan.FileVersion;
            }

            return await SaveImportAsync(context, file, scan, cancellationToken, reportProgress);
        }
        catch (Exception)
        {
            if (file.FileHash is null && file.FileSizeBytes > 0)
            {
                file.FileHash = Convert.ToHexString(hash.GetHashAndReset());
            }

            await RecordFailedAttemptAsync(file);
            throw;
        }
    }

    private static FileStream OpenUploadBuffer()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), options);
    }

    private static Task<DuplicateFileDetails?> FindDuplicateAsync(AppDbContext context, string fileHash,
        CancellationToken cancellationToken) => context.ImportedFiles
        .Where(file => file.Succeeded && file.FileHash == fileHash)
        .Select(file => new DuplicateFileDetails(file.ImportedAt, file.OriginalFileName))
        .SingleOrDefaultAsync(cancellationToken);

    private static async Task<ImportResult> SaveImportAsync(AppDbContext context, ImportedFile file,
        ParsedScan scan, CancellationToken cancellationToken,
        Func<ScanImportProgress, Task>? reportProgress)
    {
        // SQLite serializes writers. Recheck after taking the write transaction in case another import finished.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var duplicate = await FindDuplicateAsync(context, file.FileHash!, cancellationToken);
        if (duplicate is not null)
        {
            return new ImportResult(ImportStatus.Duplicate, 0, duplicate);
        }

        var records = scan.Records;
        var auctionsToImport = records.Where(record => record.BuyoutPrice != 0).ToArray();
        if (reportProgress is not null)
        {
            await reportProgress(new(ScanImportPhase.Importing, Total: auctionsToImport.Length));
        }

        var importedFactions = auctionsToImport.Select(record => record.FactionName)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var factions = await context.Factions.ToDictionaryAsync(faction => faction.Name, StringComparer.Ordinal,
            cancellationToken);
        var coveredFactions = importedFactions.Concat(scan.CoveredFactions.Where(
            name => name is "_Alliance" or "_Neutral" or "_Horde")).Distinct(StringComparer.Ordinal);
        foreach (var factionName in coveredFactions)
        {
            if (!factions.ContainsKey(factionName))
            {
                var faction = new Faction { Name = factionName };
                factions.Add(factionName, faction);
                context.Factions.Add(faction);
            }
            context.FactionScanCoverages.Add(new FactionScanCoverage
            {
                Faction = factions[factionName],
                ImportedFile = file
            });
        }

        var lastScanned = records.Select(record => (DateTime?)record.ScannedTimestamp).Max();
        file.EarliestScannedAt = lastScanned;
        file.LatestScannedAt = lastScanned;
        file.RecordsImported = auctionsToImport.Length;
        file.Succeeded = true;
        context.ImportedFiles.Add(file);
        await context.SaveChangesAsync(cancellationToken);

        var imported = 0;
        var lastScannedTimestamp = AppDbContext.NormalizeUtc(lastScanned ?? file.ImportedAt);
        foreach (var batch in auctionsToImport.Chunk(BatchSize))
        {
            var itemIds = batch.Select(record => record.ItemId).Distinct().ToArray();
            var catalogIds = (await context.ItemData.Where(item => itemIds.Contains(item.ItemId))
                .Select(item => item.ItemId).ToListAsync(cancellationToken)).ToHashSet();
            await SqliteBatchInsert.ExecuteAsync(context, InsertAuctionsSql, 14, batch, record =>
            [
                factions[record.FactionName].Id,
                file.Id,
                record.ItemId,
                catalogIds.Contains(record.ItemId) ? record.ItemId : (int?)null,
                record.ItemLevel,
                record.ItemType,
                record.ItemSubType,
                record.ItemName,
                record.Quantity,
                record.BuyoutPrice,
                record.BuyoutPrice,
                AppDbContext.NormalizeUtc(record.ScannedTimestamp),
                lastScannedTimestamp,
                record.SellerName
            ], cancellationToken);
            imported += batch.Length;
            if (reportProgress is not null)
            {
                await reportProgress(new(ScanImportPhase.Importing, imported, auctionsToImport.Length));
            }
        }

        if (lastScanned is { } scanTime && imported > 0)
        {
            await PurgeAffectedStatisticsAsync(context, file.Id, scanTime, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new ImportResult(ImportStatus.Success, file.RecordsImported)
        {
            RecordsDropped = records.Count - file.RecordsImported,
            ImportedFactions = importedFactions,
            LatestScannedAt = file.LatestScannedAt
        };
    }

    private static async Task PurgeAffectedStatisticsAsync(AppDbContext context, int fileId, DateTime scanTime,
        CancellationToken cancellationToken)
    {
        var items = context.AuctionEntries.Where(entry => entry.ImportedFileId == fileId &&
                entry.BuyoutPrice > 0 && entry.Quantity > 0)
            .Select(entry => new { entry.FactionId, entry.ItemId }).Distinct();

        var affectedSlots = from item in items
                            join slot in context.ItemTimeSlotStatCaches on item equals new { slot.FactionId, slot.ItemId }
                            where slot.StartUtc <= scanTime && scanTime < slot.EndUtc
                            select slot.Id;
        await context.ItemTimeSlotStatCaches.Where(slot => affectedSlots.Contains(slot.Id))
            .ExecuteDeleteAsync(cancellationToken);

        var affectedLookbacks = from item in items
                                join window in context.ScreenerSlotStatCaches on item equals new { window.FactionId, window.ItemId }
                                where window.StartUtc <= scanTime && scanTime <= window.EndUtc
                                select window.Id;
        await context.ScreenerSlotStatCaches.Where(window => affectedLookbacks.Contains(window.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }

    private async Task RecordFailedAttemptAsync(ImportedFile file)
    {
        // The upload token may already be cancelled after a disconnect.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(timeout.Token);
            context.Database.SetCommandTimeout(5);
            context.ImportedFiles.Add(new ImportedFile
            {
                OriginalFileName = file.OriginalFileName,
                ImportedAt = file.ImportedAt,
                FileHash = file.FileHash,
                FileSizeBytes = file.FileSizeBytes,
                FileVersion = file.FileVersion
            });
            await context.SaveChangesAsync(timeout.Token);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not record the failed import of {FileName}.", file.OriginalFileName);
        }
    }
}
