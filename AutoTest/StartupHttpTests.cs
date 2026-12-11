using System.Net;
using AutoTest.Utils;
using Core.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoTest;

public sealed class StartupHttpTests : IDisposable
{
    private const string BaselineMigration = "20261211130446_InitialBaseline";
    private readonly DirectoryInfo _storage = Directory.CreateTempSubdirectory("wowahstats-tests-");

    private string DatabasePath => Path.Combine(_storage.FullName, "wowahstats.db");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DashboardStartsWithCurrentSchemaInWalMode(bool hasBaseline)
    {
        if (hasBaseline)
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                ForeignKeys = true,
                Pooling = false
            }.ToString();
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
            await using var baselineContext = new AppDbContext(options);
            await baselineContext.Database.MigrateAsync(BaselineMigration);
        }

        var keysInMemory = new InMemoryKeyRepository();
        await using var app = new TestWebApp(_storage.FullName, keysInMemory);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        var dashboard = await client.GetStringAsync("/");

        Assert.Contains("Tracked Items", dashboard);
        Assert.Contains("Imported Scans", dashboard);
        Assert.Contains("Faction", dashboard);
        Assert.Contains("<dd>0</dd>", dashboard);
        Assert.Contains("<dd>None</dd>", dashboard);
        Assert.Contains("Last Scan: Never", dashboard);
        Assert.Contains("Auc-ScanData.lua", dashboard);
        Assert.Contains("href=\"/upload\"", dashboard);
        var keys = new DirectoryInfo(Path.Combine(_storage.FullName, "keys"));
        Assert.True(keys.Exists);
        Assert.Empty(keys.EnumerateFiles());

        using var upload = await client.GetAsync("/upload");
        Assert.Equal(HttpStatusCode.NotFound, upload.StatusCode);

        var css = await client.GetStringAsync("/css/app.css");
        Assert.Contains("color-scheme: dark", css);

        var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var context = await factory.CreateDbContextAsync();
        Assert.Collection(await context.Database.GetAppliedMigrationsAsync(),
            migration => Assert.Equal(BaselineMigration, migration),
            migration => Assert.EndsWith("_AddBattleNetUser", migration),
            migration => Assert.EndsWith("_AddAuditEvent", migration),
            migration => Assert.EndsWith("_AddBattleNetUserDomains", migration),
            migration => Assert.EndsWith("_AddAuctionSnapshots", migration),
            migration => Assert.EndsWith("_AddAuctionImportHistory", migration));

        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", await command.ExecuteScalarAsync());
        command.CommandText = "PRAGMA foreign_keys;";
        Assert.Equal(1L, await command.ExecuteScalarAsync());
        command.CommandText = """
            SELECT name FROM sqlite_schema
            WHERE type = 'table' AND name NOT GLOB 'sqlite_*' AND name NOT GLOB '__EF*'
            ORDER BY name;
            """;
        await using (var tables = await command.ExecuteReaderAsync())
        {
            var names = new List<string>();
            while (await tables.ReadAsync())
            {
                names.Add(tables.GetString(0));
            }

            Assert.Equal(["AuctionHouseImports", "AuctionHouseIndexEntry", "AuctionHouseIndexes", "AuctionImportCycles", "AuditEvent", "BattleNetUser",
                "BattleNetUserDomains", "CommodityObservations", "CommoditySnapshots"], names);
        }

        await using var restartedApp = new TestWebApp(_storage.FullName, keysInMemory);
        using var restartedClient = restartedApp.CreateHttpsClient();
        restartedClient.DefaultRequestHeaders.Add("Cookie", client.DefaultRequestHeaders.GetValues("Cookie"));
        using var staleSession = await restartedClient.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, staleSession.StatusCode);
        Assert.Equal("/sign-in", staleSession.Headers.Location?.OriginalString);

        restartedClient.DefaultRequestHeaders.Remove("Cookie");
        await restartedApp.SeedSessionAsync(restartedClient);
        Assert.Contains("Last Scan: Never", await restartedClient.GetStringAsync("/"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartupRejectsUnsupportedDatabaseAndKeepsItsContents(bool hasUnknownMigration)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Pooling = false
        }.ToString();
        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE ExistingData (Value TEXT); INSERT INTO ExistingData VALUES ('keep me');";
            await command.ExecuteNonQueryAsync();

            if (hasUnknownMigration)
            {
                command.CommandText = """
                    CREATE TABLE __EFMigrationsHistory (MigrationId TEXT PRIMARY KEY, ProductVersion TEXT NOT NULL);
                    INSERT INTO __EFMigrationsHistory VALUES ('20260101000000_Unknown', '10.0.12');
                    """;
                await command.ExecuteNonQueryAsync();
            }
        }

        var originalDatabase = await File.ReadAllBytesAsync(DatabasePath);
        await using var app = new TestWebApp(_storage.FullName);
        var error = Assert.Throws<InvalidOperationException>(() => app.CreateClient());
        Assert.Contains("does not match the supported migration chain", error.Message);
        Assert.Equal(originalDatabase, await File.ReadAllBytesAsync(DatabasePath));
    }

    public void Dispose()
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            ForeignKeys = true
        }.ToString());
        SqliteConnection.ClearPool(connection);
        _storage.Delete(recursive: true);
    }

}
