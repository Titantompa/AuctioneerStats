using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AutoTest;

[Collection("DatabaseTests")]
public sealed class DatabaseInitializationTests
{
    [Fact]
    public async Task StartupReplacesAnOutdatedDatabaseAndPreservesTheCurrentDatabase()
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
                await outdated.Database.MigrateAsync("20261205203452_InitialBaseline");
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
}
