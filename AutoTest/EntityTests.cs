using System.Diagnostics;
using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using AutoTest.Utils;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AutoTest;

[Collection("DatabaseTests")]
public sealed class EntityTests(TestDbContextFactory factory)
{
    private const string SampleHash = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
    private static readonly DateTime ScanTime = new(2026, 11, 30, 16, 30, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ItemCatalogEntitiesRoundTripAndRejectDuplicatePrimaryKeys()
    {
        await using var context = await factory.CreateAsync();
        context.ItemData.Add(new ItemData { ItemId = 25, Name = "Worn Shortsword", Class = "Weapon", SubClass = "Sword" });
        context.ImportedItemDatabases.Add(new ImportedItemDatabase
        {
            Fingerprint = SampleHash, Timestamp = ScanTime, Etag = "\"sample\"", NumItems = 1
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var item = await context.ItemData.AsNoTracking().SingleAsync();
        Assert.Equal((25, "Worn Shortsword", "Weapon", "Sword"), (item.ItemId, item.Name, item.Class, item.SubClass));
        var import = await context.ImportedItemDatabases.AsNoTracking().SingleAsync();
        Assert.Equal((SampleHash, ScanTime, "\"sample\"", 1),
            (import.Fingerprint, import.Timestamp, import.Etag, import.NumItems));
        Assert.Equal(DateTimeKind.Utc, import.Timestamp.Kind);

        context.ItemData.Add(item);
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        context.ChangeTracker.Clear();
        context.ImportedItemDatabases.Add(import);
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task FactionGeneratesIdAndRejectsDuplicateName()
    {
        await using var context = await factory.CreateAsync();
        var faction = new Faction { Name = "_Alliance" };
        context.Factions.Add(faction);
        await context.SaveChangesAsync();

        Assert.True(faction.Id > 0);
        context.Factions.Add(new Faction { Name = faction.Name });
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Equal(faction.Id, await context.Factions.Select(entry => entry.Id).SingleAsync());
    }

    [Fact]
    public async Task FactionAcceptsAllThreeKnownNames()
    {
        await using var context = await factory.CreateAsync();
        var names = new[] { "_Alliance", "_Horde", "_Neutral" };
        context.Factions.AddRange(names.Select(name => new Faction { Name = name }));
        await context.SaveChangesAsync();

        Assert.Equal(names, await context.Factions.OrderBy(faction => faction.Name)
            .Select(faction => faction.Name).ToArrayAsync());
    }

    [Fact]
    public async Task FactionRejectsUnknownName()
    {
        await using var context = await factory.CreateAsync();
        context.Factions.Add(new Faction { Name = "_Unknown" });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task ImportedFileRejectsDuplicateSuccessfulHash()
    {
        await using var context = await factory.CreateAsync();
        context.ImportedFiles.Add(CreateImportedFile());
        await context.SaveChangesAsync();

        context.ImportedFiles.Add(CreateImportedFile());
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Equal(1, await context.ImportedFiles.CountAsync());
    }

    [Fact]
    public async Task ImportedFileRecordsFailedRetriesAndSuccessfulEmptyImport()
    {
        await using var context = await factory.CreateAsync();
        var unreadableFile = new ImportedFile
        {
            OriginalFileName = "Auc-ScanData.lua",
            ImportedAt = ScanTime
        };
        var failedFile = new ImportedFile
        {
            FileHash = SampleHash,
            OriginalFileName = unreadableFile.OriginalFileName,
            ImportedAt = ScanTime.AddMinutes(1)
        };
        var failedRetry = new ImportedFile
        {
            FileHash = SampleHash,
            OriginalFileName = unreadableFile.OriginalFileName,
            ImportedAt = ScanTime.AddMinutes(2)
        };
        var emptyImport = new ImportedFile
        {
            FileHash = SampleHash,
            FileVersion = "1.4",
            OriginalFileName = unreadableFile.OriginalFileName,
            ImportedAt = ScanTime.AddMinutes(3),
            Succeeded = true
        };
        context.ImportedFiles.AddRange(unreadableFile, failedFile, failedRetry, emptyImport);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var savedFiles = await context.ImportedFiles.OrderBy(file => file.ImportedAt).ToArrayAsync();
        Assert.Equal(new[] { false, false, false, true }, savedFiles.Select(file => file.Succeeded));
        Assert.Equal(new[] { null, SampleHash, SampleHash, SampleHash }, savedFiles.Select(file => file.FileHash));
        Assert.Equal(new[] { null, null, null, "1.4" }, savedFiles.Select(file => file.FileVersion));
        Assert.All(savedFiles, file =>
        {
            Assert.Equal(0, file.RecordsImported);
            Assert.Null(file.EarliestScannedAt);
            Assert.Null(file.LatestScannedAt);
        });
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("", false)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    public async Task ImportedFileRejectsInvalidHash(string? hash, bool succeeded)
    {
        await using var context = await factory.CreateAsync();
        var file = CreateImportedFile();
        file.FileHash = hash;
        file.Succeeded = succeeded;
        context.ImportedFiles.Add(file);

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AuctionEntryRejectsMissingForeignKey(bool missingFaction)
    {
        await using var context = await factory.CreateAsync();
        var (factionId, fileId) = await CreateParentsAsync(context);
        context.AuctionEntries.Add(missingFaction ? CreateEntry(0, fileId) : CreateEntry(factionId, 0));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task AuctionEntriesCanBeInsertedInBulk()
    {
        const int count = 2_001;
        await using var context = await factory.CreateAsync();
        var (factionId, fileId) = await CreateParentsAsync(context);
        context.ChangeTracker.AutoDetectChangesEnabled = false;

        var stopwatch = Stopwatch.StartNew();
        context.AuctionEntries.AddRange(Enumerable.Range(0, count).Select(_ => CreateEntry(factionId, fileId)));
        await context.SaveChangesAsync();
        stopwatch.Stop();

        Assert.Equal(count, await context.AuctionEntries.CountAsync());
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Inserted {count} rows in {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task AuctionEntriesCanBeFilteredByItemType()
    {
        await using var context = await factory.CreateAsync();
        var (factionId, fileId) = await CreateParentsAsync(context);
        var tradeskill = CreateEntry(factionId, fileId);
        var weapon = CreateEntry(factionId, fileId);
        weapon.ItemType = 2;
        context.AuctionEntries.AddRange(tradeskill, weapon);
        await context.SaveChangesAsync();

        Assert.Equal(tradeskill.Id, await context.AuctionEntries.Where(entry => entry.ItemType == 7)
            .Select(entry => entry.Id).SingleAsync());
    }

    [Fact]
    public async Task AuctionEntriesCanBeFilteredByPrice()
    {
        await using var context = await factory.CreateAsync();
        var (factionId, fileId) = await CreateParentsAsync(context);
        var expensive = CreateEntry(factionId, fileId, price: 100_001);
        var atThreshold = CreateEntry(factionId, fileId, price: 100_000);
        context.AuctionEntries.AddRange(expensive, atThreshold);
        await context.SaveChangesAsync();

        Assert.Equal(expensive.Id, await context.AuctionEntries.Where(entry => entry.Price > 100_000)
            .Select(entry => entry.Id).SingleAsync());
    }

    [Fact]
    public async Task TimestampsRoundTripAsUtc()
    {
        await using var context = await factory.CreateAsync();
        var (factionId, fileId) = await CreateParentsAsync(context);
        var file = await context.ImportedFiles.SingleAsync();
        var localImportTime = new DateTime(2026, 11, 30, 19, 0, 0, DateTimeKind.Local);
        file.ImportedAt = localImportTime;
        var entry = CreateEntry(factionId, fileId);
        entry.ScannedTimestamp = DateTime.SpecifyKind(ScanTime, DateTimeKind.Unspecified);
        context.AuctionEntries.Add(entry);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var savedFile = await context.ImportedFiles.SingleAsync();
        var savedEntry = await context.AuctionEntries.SingleAsync();
        AssertUtc(localImportTime.ToUniversalTime(), savedFile.ImportedAt);
        AssertUtc(ScanTime, Assert.IsType<DateTime>(savedFile.EarliestScannedAt));
        AssertUtc(ScanTime.AddMinutes(1), Assert.IsType<DateTime>(savedFile.LatestScannedAt));
        AssertUtc(ScanTime, savedEntry.ScannedTimestamp);
        AssertUtc(entry.LastScannedTimestamp, savedEntry.LastScannedTimestamp);
    }

    [Fact]
    public async Task CacheResultsWithTheSameSlotKeyRoundTripIndependently()
    {
        await using var context = await factory.CreateAsync();
        var faction = new Faction { Name = "_Alliance" };
        context.Factions.Add(faction);
        await context.SaveChangesAsync();

        // A seven-day local window can span 167 hours across a spring clock change.
        var end = new DateTime(2026, 3, 30, 22, 0, 0, DateTimeKind.Utc);
        var start = end.AddHours(-167);
        const int itemId = 2589;
        var wholeSlot = CreateTimeSlotRow(faction.Id, itemId, start, end);
        wholeSlot.MinUnitPrice = 90;
        wholeSlot.P5UnitPrice = 100;
        wholeSlot.P25UnitPrice = 105;
        wholeSlot.MedianUnitPrice = 110;
        wholeSlot.SnapshotCount = 2;
        wholeSlot.AvgListedUnits = 32.5;
        var screener = CreateScreenerRow(faction.Id, itemId, start, end);
        screener.LowestHourlyP5UnitPrice = 100;
        screener.HighestHourlyP5UnitPrice = 112;
        screener.SpreadPercentage = 12.345678901234567890123456789m;
        var screenerWithoutSpread = CreateScreenerRow(faction.Id, itemId, start.AddDays(-1), end);
        screenerWithoutSpread.HighestHourlyP5UnitPrice = 100;
        context.ItemTimeSlotStatCaches.Add(wholeSlot);
        context.ScreenerSlotStatCaches.AddRange(screener, screenerWithoutSpread);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var savedWholeSlot = await context.ItemTimeSlotStatCaches.SingleAsync(row => row.FactionId == faction.Id
            && row.ItemId == itemId && row.StartUtc == start && row.EndUtc == end);
        var savedScreener = await context.ScreenerSlotStatCaches.SingleAsync(row => row.FactionId == faction.Id
            && row.ItemId == itemId && row.StartUtc == start && row.EndUtc == end);
        AssertUtc(start, savedWholeSlot.StartUtc);
        AssertUtc(end, savedWholeSlot.EndUtc);
        AssertUtc(start, savedScreener.StartUtc);
        AssertUtc(end, savedScreener.EndUtc);
        Assert.Equal(90L, savedWholeSlot.MinUnitPrice);
        Assert.Equal(100L, savedWholeSlot.P5UnitPrice);
        Assert.Equal(105L, savedWholeSlot.P25UnitPrice);
        Assert.Equal(110L, savedWholeSlot.MedianUnitPrice);
        Assert.Equal(2, savedWholeSlot.SnapshotCount);
        Assert.Equal(32.5, savedWholeSlot.AvgListedUnits);
        Assert.Equal(100L, savedScreener.LowestHourlyP5UnitPrice);
        Assert.Equal(112L, savedScreener.HighestHourlyP5UnitPrice);
        Assert.Equal(screener.SpreadPercentage, savedScreener.SpreadPercentage);

        var withoutSpread = await context.ScreenerSlotStatCaches.SingleAsync(row => row.Id == screenerWithoutSpread.Id);
        Assert.Equal(0L, withoutSpread.LowestHourlyP5UnitPrice);
        Assert.Equal(100L, withoutSpread.HighestHourlyP5UnitPrice);
        Assert.Null(withoutSpread.SpreadPercentage);
    }

    [Fact]
    public Task ItemTimeSlotStatCacheEnforcesFactionAndUniqueSlotKey() =>
        AssertCacheConstraintsAsync<ItemTimeSlotStatCache>(CreateTimeSlotRow);

    [Fact]
    public Task ScreenerSlotStatCacheEnforcesFactionAndUniqueSlotKey() =>
        AssertCacheConstraintsAsync<ScreenerSlotStatCache>(CreateScreenerRow);

    private async Task AssertCacheConstraintsAsync<TCache>(Func<int, int, DateTime, DateTime, TCache> createRow)
        where TCache : class
    {
        await using var context = await factory.CreateAsync();
        var cache = context.Set<TCache>();
        var alliance = new Faction { Name = "_Alliance" };
        var horde = new Faction { Name = "_Horde" };
        context.Factions.AddRange(alliance, horde);
        await context.SaveChangesAsync();

        const int linen = 2589;
        const int wool = 2592;
        var end = ScanTime;
        var start = end.AddHours(-1);
        cache.AddRange(
            createRow(alliance.Id, linen, start, end),
            createRow(alliance.Id, linen, end.AddDays(-7), end),
            createRow(alliance.Id, linen, end.AddDays(-30), end),
            createRow(alliance.Id, linen, start, end.AddHours(1)),
            createRow(horde.Id, linen, start, end),
            createRow(alliance.Id, wool, start, end));
        await context.SaveChangesAsync();
        Assert.Equal(6, await cache.CountAsync());

        var duplicate = cache.Add(createRow(alliance.Id, linen, start, end));
        var duplicateError = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Equal(2067, Assert.IsType<SqliteException>(duplicateError.InnerException).SqliteExtendedErrorCode);
        duplicate.State = EntityState.Detached;

        cache.Add(createRow(int.MaxValue, linen, start, end));
        var factionError = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Equal(787, Assert.IsType<SqliteException>(factionError.InnerException).SqliteExtendedErrorCode);
    }

    private static ItemTimeSlotStatCache CreateTimeSlotRow(int factionId, int itemId, DateTime start, DateTime end) => new()
    {
        FactionId = factionId,
        ItemId = itemId,
        StartUtc = start,
        EndUtc = end
    };

    private static ScreenerSlotStatCache CreateScreenerRow(int factionId, int itemId, DateTime start, DateTime end) => new()
    {
        FactionId = factionId,
        ItemId = itemId,
        StartUtc = start,
        EndUtc = end
    };

    private static async Task<(int FactionId, int FileId)> CreateParentsAsync(AppDbContext context)
    {
        var faction = new Faction { Name = "_Alliance" };
        var file = CreateImportedFile();
        context.AddRange(faction, file);
        await context.SaveChangesAsync();
        return (faction.Id, file.Id);
    }

    private static ImportedFile CreateImportedFile() => new()
    {
        FileHash = SampleHash,
        FileVersion = "1.4",
        OriginalFileName = "Auc-ScanData.lua",
        ImportedAt = ScanTime.AddHours(1),
        EarliestScannedAt = ScanTime,
        LatestScannedAt = ScanTime.AddMinutes(1),
        Succeeded = true
    };

    private static AuctionEntry CreateEntry(int factionId, int fileId, long price = 10_000) => new()
    {
        FactionId = factionId,
        ImportedFileId = fileId,
        ItemId = 2589,
        ItemName = "Linen Cloth",
        ItemType = 7,
        ItemSubType = 5,
        Quantity = 1,
        Price = price,
        ScannedTimestamp = ScanTime,
        LastScannedTimestamp = ScanTime.AddMinutes(1)
    };

    private static void AssertUtc(DateTime expected, DateTime actual)
    {
        Assert.Equal(expected, actual);
        Assert.Equal(DateTimeKind.Utc, actual.Kind);
    }
}
