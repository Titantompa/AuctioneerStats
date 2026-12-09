using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using AutoTest.Utils;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoTest;

[Collection("DatabaseTests")]
public sealed class DatabaseInitializationTests
{
    [Fact]
    public async Task CoverageMigrationKeepsScansCatalogAndCachesFromThePreviousSchema()
    {
        var directory = Directory.CreateTempSubdirectory("auctioneer-stats-tests-");
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory.FullName, "auctionstats.db"),
            ForeignKeys = true
        }.ToString();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
        var timestamp = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc);
        var end = timestamp.AddHours(1);
        var fingerprint = new string('A', 64);

        try
        {
            await using (var previous = new AppDbContext(options))
            {
                await previous.Database.MigrateAsync("20261207070203_AddItemDatabase");
                await previous.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Factions (Id, Name) VALUES (1, '_Alliance');
                    INSERT INTO ItemData (ItemId, Name, Class, SubClass) VALUES (25, 'Worn Shortsword', 'Weapon', 'Sword');
                    INSERT INTO ImportedItemDatabases (Fingerprint, Timestamp, NumItems) VALUES ({fingerprint}, {timestamp}, 1);
                    INSERT INTO ImportedFiles (Id, FileHash, OriginalFileName, FileSizeBytes, ImportedAt,
                        LatestScannedAt, RecordsImported, Succeeded)
                    VALUES (1, {fingerprint}, 'old.lua', 200, {timestamp}, {timestamp}, 2, 1),
                           (2, NULL, 'failed.lua', 100, {timestamp}, NULL, 0, 0);
                    INSERT INTO AuctionEntries (FactionId, ImportedFileId, ItemId, ItemDataId, ItemName, ItemType,
                        ItemSubType, ItemLevel, Quantity, Price, BuyoutPrice, ScannedTimestamp, LastScannedTimestamp)
                    VALUES (1, 1, 25, 25, 'Worn Shortsword', 2, 7, 1, 1, 100, 100, {timestamp}, {timestamp}),
                           (1, 1, 25, 25, 'Worn Shortsword', 2, 7, 1, 1, 200, 200, {timestamp}, {timestamp});
                    INSERT INTO ItemTimeSlotStatCaches (FactionId, ItemId, StartUtc, EndUtc, MinUnitPrice,
                        P5UnitPrice, P25UnitPrice, MedianUnitPrice, SnapshotCount, AvgListedUnits)
                    VALUES (1, 25, {timestamp}, {end}, 100, 100, 100, 100, 1, 2);
                    INSERT INTO ScreenerSlotStatCaches (FactionId, ItemId, StartUtc, EndUtc,
                        LowestHourlyP5UnitPrice, HighestHourlyP5UnitPrice, SpreadPercentage)
                    VALUES (1, 25, {timestamp}, {end}, 100, 100, '0.0');
                    """);
            }

            await using var app = new FileBackedAuctionApp(directory.FullName);
            var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var current = await factory.CreateDbContextAsync();
            Assert.Empty(await current.Database.GetPendingMigrationsAsync());
            Assert.Equal(2, await current.ImportedFiles.CountAsync());
            Assert.Equal(2, await current.AuctionEntries.CountAsync(entry => entry.ItemDataId == 25));
            Assert.Equal("Worn Shortsword", (await current.ItemData.SingleAsync()).Name);
            Assert.Equal(fingerprint, (await current.ImportedItemDatabases.SingleAsync()).Fingerprint);
            Assert.Equal(100, (await current.ItemTimeSlotStatCaches.SingleAsync()).P5UnitPrice);
            Assert.Equal(100, (await current.ScreenerSlotStatCaches.SingleAsync()).LowestHourlyP5UnitPrice);
            var coverage = await current.FactionScanCoverages.Include(row => row.ImportedFile).SingleAsync();
            Assert.Equal(1, coverage.FactionId);
            Assert.Equal(1, coverage.ImportedFileId);
            Assert.Equal(timestamp, coverage.ImportedFile.LatestScannedAt);
        }
        finally
        {
            await using var cleanup = new AppDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
            directory.Delete();
        }
    }

    [Fact]
    public async Task AppStartupUpgradesPreCatalogDatabaseAndPreservesDataOnRestart()
    {
        var directory = Directory.CreateTempSubdirectory("auctioneer-stats-tests-");
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory.FullName, "auctionstats.db"),
            ForeignKeys = true
        }.ToString();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
        var timestamp = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc);
        var fingerprint = new string('A', 64);

        try
        {
            await using (var outdated = new AppDbContext(options))
            {
                await outdated.Database.MigrateAsync("20261206162956_SplitScreenerSlotStatCache");
                Assert.Contains("20261207070203_AddItemDatabase", await outdated.Database.GetPendingMigrationsAsync());
                await outdated.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Factions (Id, Name) VALUES (1, '_Alliance');
                    INSERT INTO ImportedFiles (Id, FileHash, OriginalFileName, FileSizeBytes, ImportedAt, RecordsImported, Succeeded)
                    VALUES (1, {fingerprint}, 'old.lua', 100, {timestamp}, 1, 1);
                    INSERT INTO AuctionEntries (FactionId, ImportedFileId, ItemId, ItemName, ItemType, ItemSubType, ItemLevel,
                        Quantity, Price, BuyoutPrice, ScannedTimestamp, LastScannedTimestamp)
                    VALUES (1, 1, 25, 'Worn Shortsword', 2, 7, 1, 1, 100, 100, {timestamp}, {timestamp});
                    """);
                Assert.Equal(1, await outdated.AuctionEntries.CountAsync());
            }

            await using (var app = new FileBackedAuctionApp(directory.FullName))
            {
                var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
                await using var context = await factory.CreateDbContextAsync();
                Assert.Empty(await context.Database.GetPendingMigrationsAsync());
                var existing = await context.AuctionEntries.SingleAsync();
                var coverage = await context.FactionScanCoverages.Include(row => row.ImportedFile).SingleAsync();
                Assert.Equal(existing.FactionId, coverage.FactionId);
                Assert.Equal(existing.ImportedFileId, coverage.ImportedFileId);
                Assert.Equal(timestamp, coverage.ImportedFile.LatestScannedAt);
                Assert.Equal(DateTimeKind.Utc, coverage.ImportedFile.LatestScannedAt!.Value.Kind);
                Assert.False(await context.ItemData.AnyAsync());
                Assert.False(await context.ImportedItemDatabases.AnyAsync());

                context.ItemData.Add(new ItemData { ItemId = 25, Name = "Worn Shortsword", Class = "Weapon", SubClass = "Sword" });
                context.ImportedItemDatabases.Add(new ImportedItemDatabase
                {
                    Fingerprint = fingerprint, Timestamp = timestamp, Etag = "\"catalog\"", NumItems = 1
                });
                await context.SaveChangesAsync();
            }

            await using var restarted = new FileBackedAuctionApp(directory.FullName);
            var restartedFactory = restarted.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var restartedContext = await restartedFactory.CreateDbContextAsync();
            var item = await restartedContext.ItemData.SingleAsync();
            var import = await restartedContext.ImportedItemDatabases.SingleAsync();
            Assert.Equal((25, "Worn Shortsword", "Weapon", "Sword"), (item.ItemId, item.Name, item.Class, item.SubClass));
            Assert.Equal((fingerprint, timestamp, "\"catalog\"", 1),
                (import.Fingerprint, import.Timestamp, import.Etag, import.NumItems));
        }
        finally
        {
            await using var cleanup = new AppDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
            directory.Delete();
        }
    }

    [Fact]
    public async Task AppStartupAppliesCacheSplitAndPreservesBothCachesOnRestart()
    {
        var directory = Directory.CreateTempSubdirectory("auctioneer-stats-tests-");
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory.FullName, "auctionstats.db"),
            ForeignKeys = true
        }.ToString();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
        var start = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc);
        var end = start.AddHours(1);

        try
        {
            await using (var outdated = new AppDbContext(options))
            {
                await outdated.Database.MigrateAsync("20261206160854_AddItemTimeSlotStatCache");
                Assert.Contains("20261206162956_SplitScreenerSlotStatCache", await outdated.Database.GetPendingMigrationsAsync());
                outdated.Factions.Add(new Faction { Name = "_Horde" });
                await outdated.SaveChangesAsync();
            }

            await using (var app = new FileBackedAuctionApp(directory.FullName))
            {
                var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
                await using var context = await factory.CreateDbContextAsync();
                Assert.Empty(await context.Database.GetPendingMigrationsAsync());
                Assert.Equal("_Horde", await context.Factions.Select(faction => faction.Name).SingleAsync());
                Assert.False(await context.ItemTimeSlotStatCaches.AnyAsync());
                Assert.False(await context.ScreenerSlotStatCaches.AnyAsync());

                var faction = new Faction { Name = "_Alliance" };
                context.ItemTimeSlotStatCaches.Add(new ItemTimeSlotStatCache
                {
                    Faction = faction,
                    ItemId = 2589,
                    StartUtc = start,
                    EndUtc = end,
                    MinUnitPrice = 200,
                    P5UnitPrice = 200,
                    P25UnitPrice = 200,
                    MedianUnitPrice = 200,
                    SnapshotCount = 1,
                    AvgListedUnits = 15
                });
                context.ScreenerSlotStatCaches.Add(new ScreenerSlotStatCache
                {
                    Faction = faction,
                    ItemId = 2589,
                    StartUtc = start,
                    EndUtc = end,
                    LowestHourlyP5UnitPrice = 200,
                    HighestHourlyP5UnitPrice = 200,
                    SpreadPercentage = 0m
                });
                await context.SaveChangesAsync();
            }

            await using var restarted = new FileBackedAuctionApp(directory.FullName);
            var restartedFactory = restarted.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var restartedContext = await restartedFactory.CreateDbContextAsync();
            var saved = await restartedContext.ItemTimeSlotStatCaches.Include(row => row.Faction).SingleAsync();
            var screener = await restartedContext.ScreenerSlotStatCaches.SingleAsync();
            Assert.Equal("_Alliance", saved.Faction.Name);
            Assert.Equal(2589, saved.ItemId);
            Assert.Equal(start, saved.StartUtc);
            Assert.Equal(end, saved.EndUtc);
            Assert.Equal(200L, saved.P5UnitPrice);
            Assert.Equal(1, saved.SnapshotCount);
            Assert.Equal(saved.FactionId, screener.FactionId);
            Assert.Equal(saved.ItemId, screener.ItemId);
            Assert.Equal(start, screener.StartUtc);
            Assert.Equal(end, screener.EndUtc);
            Assert.Equal(200L, screener.LowestHourlyP5UnitPrice);
            Assert.Equal(200L, screener.HighestHourlyP5UnitPrice);
            Assert.Equal(0m, screener.SpreadPercentage);
        }
        finally
        {
            await using var cleanup = new AppDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
            directory.Delete();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupPreservesDataAndRejectsRetiredMigrationHistory(bool withRetiredMigrations)
    {
        var directory = Directory.CreateTempSubdirectory("auctioneer-stats-tests-");
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory.FullName, "auctionstats.db"),
            ForeignKeys = true
        }.ToString();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;

        try
        {
            await using (var outdated = new AppDbContext(options))
            {
                if (withRetiredMigrations)
                {
                    await outdated.Database.MigrateAsync("20261206093000_CreateAuctionSchema");
                    await outdated.Database.ExecuteSqlRawAsync("""
                        DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261206093000_CreateAuctionSchema';
                        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES
                            ('20261205213140_AddFactionImportedFileAuctionEntry', '10.0.12'),
                            ('20261206072800_AddImportedFileVersion', '10.0.12'),
                            ('20261206072900_TrackImportOutcomes', '10.0.12');
                        """);
                }
                else
                {
                    await outdated.Database.MigrateAsync("20261205203452_InitialBaseline");
                }

                await outdated.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
                await outdated.Database.ExecuteSqlRawAsync("CREATE TABLE LegacyData (Value TEXT NOT NULL);");
                await outdated.Database.ExecuteSqlRawAsync("INSERT INTO LegacyData VALUES ('old data');");
            }

            await using (var rebuilt = new AppDbContext(options))
            {
                if (withRetiredMigrations)
                {
                    await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseInitializer.InitializeAsync(rebuilt));
                    Assert.Equal("old data", await rebuilt.Database.SqlQueryRaw<string>(
                        "SELECT Value FROM LegacyData").SingleAsync());
                    return;
                }

                await DatabaseInitializer.InitializeAsync(rebuilt);
                Assert.Empty(await rebuilt.Database.GetPendingMigrationsAsync());
                Assert.Equal("old data", await rebuilt.Database.SqlQueryRaw<string>(
                    "SELECT Value FROM LegacyData").SingleAsync());
                Assert.Equal("wal", await rebuilt.Database.SqlQueryRaw<string>(
                    "SELECT journal_mode AS Value FROM pragma_journal_mode").SingleAsync());
                rebuilt.Factions.Add(new Faction { Name = "_Alliance" });
                await rebuilt.SaveChangesAsync();
            }

            await using var current = new AppDbContext(options);
            await DatabaseInitializer.InitializeAsync(current);
            Assert.Equal("_Alliance", await current.Factions.Select(faction => faction.Name).SingleAsync());
        }
        finally
        {
            await using var cleanup = new AppDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
            directory.Delete();
        }
    }

    private sealed class FileBackedAuctionApp(string dataDirectory) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Storage:DataDirectory", dataDirectory);
            builder.UseSetting("Logging:EventLog:LogLevel:Default", "None");
            builder.ConfigureTestServices(services =>
                services.PostConfigure<KeyManagementOptions>(options => options.XmlRepository = new InMemoryKeyRepository()));
        }
    }
}
