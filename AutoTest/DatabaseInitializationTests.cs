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
                var pending = Assert.Single(await outdated.Database.GetPendingMigrationsAsync());
                Assert.EndsWith("_SplitScreenerSlotStatCache", pending);
                outdated.Factions.Add(new Faction { Name = "_Horde" });
                await outdated.SaveChangesAsync();
            }

            await using (var app = new FileBackedAuctionApp(directory.FullName))
            {
                var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
                await using var context = await factory.CreateDbContextAsync();
                Assert.Empty(await context.Database.GetPendingMigrationsAsync());
                Assert.False(await context.Factions.AnyAsync());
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
    public async Task StartupReplacesAnOutdatedDatabaseAndPreservesTheCurrentDatabase(bool withRetiredMigrations)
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
                await DatabaseInitializer.InitializeAsync(rebuilt);
                Assert.Empty(await rebuilt.Database.GetPendingMigrationsAsync());
                Assert.Equal(0, await rebuilt.Database.SqlQueryRaw<int>(
                    "SELECT COUNT(*) AS Value FROM sqlite_master WHERE name = 'LegacyData'").SingleAsync());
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
