using System.Security.Cryptography;
using System.Text;
using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using AuctioneerStats.Services;
using AuctioneerStats.Services.Models;
using AutoTest.Utils;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoTest;

[Collection("DatabaseTests")]
public sealed class ScanImportServiceTests(TestDbContextFactory databaseFactory)
{
    [Fact]
    public async Task DropsZeroBuyoutsAndReturnsOriginalDetailsForDuplicate()
    {
        await using var database = await databaseFactory.CreateAsync();
        var alliance = new Faction { Name = "_Alliance" };
        database.Factions.Add(alliance);
        await database.SaveChangesAsync();

        var service = CreateService(database);
        const long firstTimestamp = 1795924718;
        const long lastTimestamp = firstTimestamp + 60;
        var data = Encoding.UTF8.GetBytes(Scan(
            FactionScan("_Alliance", [Tuple(100, firstTimestamp, buyout: 200)]),
            FactionScan("_Horde", [Tuple(101, firstTimestamp + 30, buyout: 300)]),
            FactionScan("_Neutral", [Tuple(102, lastTimestamp, buyout: 0)])));
        using var original = new MemoryStream(data);
        using var retry = new MemoryStream(data);
        var progress = new List<ScanImportProgress>();
        var imported = await service.ImportFileAsync(original, "Original.lua", reportProgress: update =>
        {
            progress.Add(update);
            return Task.CompletedTask;
        });
        var duplicate = await service.ImportFileAsync(retry, "Renamed.lua");

        var file = await database.ImportedFiles.SingleAsync();
        var entries = await database.AuctionEntries.Include(entry => entry.Faction).OrderBy(entry => entry.ItemId)
            .ToArrayAsync();
        var lastScannedAt = DateTimeOffset.FromUnixTimeSeconds(lastTimestamp).UtcDateTime;
        Assert.Equal(ImportStatus.Success, imported.ImportStatus);
        Assert.Equal(2, imported.RecordsImported);
        Assert.Equal(1, imported.RecordsDropped);
        Assert.Equal(new[] { "_Alliance", "_Horde" }, imported.ImportedFactions);
        Assert.Equal(lastScannedAt, imported.LatestScannedAt);
        Assert.Equal(new ScanImportProgress[]
        {
            new(ScanImportPhase.Uploading, data.Length),
            new(ScanImportPhase.Parsing),
            new(ScanImportPhase.Importing, Total: 2),
            new(ScanImportPhase.Importing, Completed: 2, Total: 2)
        }, progress);
        Assert.True(original.CanRead);
        Assert.True(duplicate.IsDuplicate);
        Assert.Equal(0, duplicate.RecordsImported);
        Assert.Equal(0, duplicate.RecordsDropped);
        Assert.Equal(new DuplicateFileDetails(file.ImportedAt, "Original.lua"), duplicate.DuplicateInfo);
        Assert.True(file.Succeeded);
        Assert.Equal("1.4", file.FileVersion);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(data)), file.FileHash);
        Assert.Equal(data.Length, file.FileSizeBytes);
        Assert.Equal(2, file.RecordsImported);
        Assert.Equal(lastScannedAt, file.EarliestScannedAt);
        Assert.Equal(lastScannedAt, file.LatestScannedAt);
        Assert.Equal(2, entries.Length);
        Assert.Equal(alliance.Id, entries[0].FactionId);
        Assert.Equal("_Horde", entries[1].Faction.Name);
        Assert.Equal(new[] { "_Alliance", "_Horde", "_Neutral" }, await database.FactionScanCoverages
            .OrderBy(coverage => coverage.Faction.Name).Select(coverage => coverage.Faction.Name).ToArrayAsync());
        Assert.Equal(200, entries[0].BuyoutPrice);
        Assert.Equal(200, entries[0].Price);
        Assert.Equal(300, entries[1].Price);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(firstTimestamp).UtcDateTime, entries[0].ScannedTimestamp);
        Assert.All(entries, entry =>
        {
            Assert.Equal(lastScannedAt, entry.LastScannedTimestamp);
            Assert.Equal(DateTimeKind.Utc, entry.LastScannedTimestamp.Kind);
            Assert.Equal(DateTimeKind.Utc, entry.ScannedTimestamp.Kind);
            Assert.Null(entry.SellerName);
        });
    }

    [Fact]
    public async Task ScanWithOnlyZeroBuyoutsRecordsCoverageWithoutCreatingAuctions()
    {
        await using var database = await databaseFactory.CreateAsync();
        const long timestamp = 1795924718;
        var data = Encoding.UTF8.GetBytes(Scan(FactionScan("_Alliance", [Tuple(100, timestamp, buyout: 0)])));
        using var stream = new MemoryStream(data);

        var result = await CreateService(database).ImportFileAsync(stream, "NoBuyouts.lua");

        Assert.Equal(ImportStatus.Success, result.ImportStatus);
        Assert.Equal(0, result.RecordsImported);
        Assert.Equal(1, result.RecordsDropped);
        Assert.Empty(result.ImportedFactions);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime, result.LatestScannedAt);
        var file = await database.ImportedFiles.SingleAsync();
        Assert.True(file.Succeeded);
        Assert.Equal(0, file.RecordsImported);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime, file.LatestScannedAt);
        Assert.False(await database.AuctionEntries.AnyAsync());
        var coverage = await database.FactionScanCoverages.Include(row => row.Faction).SingleAsync();
        Assert.Equal("_Alliance", coverage.Faction.Name);
        Assert.Equal(file.Id, coverage.ImportedFileId);
    }

    [Fact]
    public async Task EmptyFactionRopesRecordCoverageWithUnknownScanTime()
    {
        await using var database = await databaseFactory.CreateAsync();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("""
            AucScanData = { Version = 1.4, scans = { ["_Alliance"] = { ropes = {} } } }
            """));
        await CreateService(database).ImportFileAsync(stream, "EmptyFaction.lua");

        var coverage = await database.FactionScanCoverages.Include(row => row.Faction)
            .Include(row => row.ImportedFile).SingleAsync();
        Assert.Equal("_Alliance", coverage.Faction.Name);
        Assert.True(coverage.ImportedFile.Succeeded);
        Assert.Null(coverage.ImportedFile.LatestScannedAt);
    }

    [Fact]
    public async Task EmptyScanSucceedsAfterInterruptedAttemptWithSameHash()
    {
        await using var database = await databaseFactory.CreateAsync();
        var service = CreateService(database);
        var data = Encoding.UTF8.GetBytes(Scan());
        using var interrupted = new InterruptedUploadStream(data, () => new IOException("Test upload connection closed."));
        await Assert.ThrowsAsync<IOException>(() => service.ImportFileAsync(interrupted, "Interrupted.lua"));
        using var stream = new MemoryStream(data);
        var result = await service.ImportFileAsync(stream, "Empty.lua");

        var failed = await database.ImportedFiles.SingleAsync(file => !file.Succeeded);
        var file = await database.ImportedFiles.SingleAsync(file => file.Succeeded);
        Assert.Equal(ImportStatus.Success, result.ImportStatus);
        Assert.Equal(0, result.RecordsImported);
        Assert.Equal(0, result.RecordsDropped);
        Assert.Equal(failed.FileHash, file.FileHash);
        Assert.Equal("1.4", file.FileVersion);
        Assert.Null(file.EarliestScannedAt);
        Assert.Null(file.LatestScannedAt);
        Assert.Empty(await database.AuctionEntries.ToArrayAsync());
    }

    [Theory]
    [InlineData("", typeof(InvalidDataException))]
    [InlineData("not Lua", typeof(InvalidDataException))]
    [InlineData("AucScanData = { Version = 2.5, scans = {} }", typeof(UnsupportedScanVersionException))]
    public async Task InvalidFilesKeepTheirFullHashOnEachAttempt(string lua, Type exceptionType)
    {
        await using var database = await databaseFactory.CreateAsync();
        var service = CreateService(database);
        var data = Encoding.UTF8.GetBytes(lua);
        foreach (var fileName in new[] { "Original.lua", "Retry.lua" })
        {
            using var stream = new MemoryStream(data);
            await Assert.ThrowsAsync(exceptionType, () => service.ImportFileAsync(stream, fileName));
        }

        var files = await database.ImportedFiles.OrderBy(file => file.Id).ToArrayAsync();
        Assert.Equal(new[] { "Original.lua", "Retry.lua" }, files.Select(file => file.OriginalFileName));
        Assert.All(files, file =>
        {
            Assert.False(file.Succeeded);
            Assert.Null(file.FileVersion);
            Assert.Equal(0, file.RecordsImported);
            Assert.Equal(data.Length, file.FileSizeBytes);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(data)), file.FileHash);
        });
        Assert.Empty(await database.AuctionEntries.ToArrayAsync());
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(7, true)]
    [InlineData(0, false)]
    public async Task InterruptedRetriesKeepTheHashOfReceivedBytes(int byteCount, bool cancelUpload)
    {
        await using var database = await databaseFactory.CreateAsync();
        var service = CreateService(database);
        var prefix = "AucScanData"u8[..byteCount].ToArray();
        foreach (var fileName in new[] { "Original.lua", "Retry.lua" })
        {
            using var cancellation = new CancellationTokenSource();
            Exception interruption = cancelUpload
                ? new OperationCanceledException(cancellation.Token)
                : new IOException("Test upload connection closed.");
            using var stream = new InterruptedUploadStream(prefix, () =>
            {
                if (cancelUpload)
                {
                    cancellation.Cancel();
                }

                return interruption;
            });
            var error = await Assert.ThrowsAsync(interruption.GetType(),
                () => service.ImportFileAsync(stream, fileName, cancellation.Token));
            Assert.Same(interruption, error);
        }

        var expectedHash = byteCount == 0 ? null : Convert.ToHexString(SHA256.HashData(prefix));
        var files = await database.ImportedFiles.OrderBy(file => file.Id).ToArrayAsync();
        Assert.Equal(new[] { "Original.lua", "Retry.lua" }, files.Select(file => file.OriginalFileName));
        Assert.All(files, file =>
        {
            Assert.False(file.Succeeded);
            Assert.Equal(0, file.RecordsImported);
            Assert.Equal(byteCount, file.FileSizeBytes);
            Assert.Equal(expectedHash, file.FileHash);
        });
        Assert.Empty(await database.AuctionEntries.ToArrayAsync());
    }

    [Fact]
    public async Task FailureAfterFirstBatchRollsBackEntriesAndRecordsFailedAttempt()
    {
        await using var database = await databaseFactory.CreateAsync();
        await database.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectLastAuction BEFORE INSERT ON AuctionEntries WHEN NEW.ItemId = 999
            BEGIN
                SELECT RAISE(ABORT, 'Test auction insert failed');
            END;
            """);

        var tuples = Enumerable.Repeat(Tuple(100), 2_000).Append(Tuple(999));
        var data = Encoding.UTF8.GetBytes(Scan(FactionScan("_Alliance", tuples)));
        using var stream = new MemoryStream(data);
        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => CreateService(database).ImportFileAsync(stream, "Batch.lua"));

        Assert.Contains("Test auction insert failed", error.InnerException!.Message);
        Assert.Empty(await database.AuctionEntries.ToArrayAsync());
        Assert.Empty(await database.Factions.ToArrayAsync());
        var file = await database.ImportedFiles.SingleAsync();
        Assert.False(file.Succeeded);
        Assert.Equal(0, file.RecordsImported);
        Assert.Equal("1.4", file.FileVersion);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(data)), file.FileHash);
        Assert.Null(file.EarliestScannedAt);
        Assert.Null(file.LatestScannedAt);
    }

    private static ScanImportService CreateService(AppDbContext database)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(database.Database.GetDbConnection()).Options;
        return new ScanImportService(new SharedConnectionFactory(options),
            new AuctioneerParser(NullLogger<AuctioneerParser>.Instance), NullLogger<ScanImportService>.Instance);
    }

    private static string Scan(params string[] factions) =>
        $$"""AucScanData = { ["Version"] = 1.4, ["scans"] = { {{string.Join(",", factions)}} } }""";

    private static string FactionScan(string faction, IEnumerable<string> tuples)
    {
        var rope = ("return {" + string.Join(",", tuples) + "}").Replace("\"", "\\\"");
        return $$"""["{{faction}}"] = { ["ropes"] = { "{{rope}}" } }""";
    }

    private static string Tuple(int itemId, long timestamp = 1795924718, long buyout = 9449) =>
        $$"""{"|Hitem:{{itemId}}:|h[Wool]|h",15,1,11,nil,1,4,{{timestamp}},"Wool",nil,1,1,true,0,42,0,{{buyout}},0,false,nil,0,"",{{itemId}},0,0,0,0,}""";

    private sealed class SharedConnectionFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }

    private sealed class InterruptedUploadStream(byte[] prefix, Func<Exception> interrupt) : MemoryStream(prefix)
    {
        public override bool CanSeek => false;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position < Length
                ? base.ReadAsync(buffer[..Math.Min(3, buffer.Length)], cancellationToken)
                : ValueTask.FromException<int>(interrupt());
    }
}
