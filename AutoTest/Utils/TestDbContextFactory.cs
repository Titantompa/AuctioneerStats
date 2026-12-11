using Core.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AutoTest.Utils;

[CollectionDefinition("DatabaseTests")]
public sealed class DatabaseTestsCollection : ICollectionFixture<TestDbContextFactory>
{
}

public sealed class TestDbContextFactory
{
    public async Task<TestDatabase> CreateDatabaseAsync()
    {
        var connectionString = CreateConnectionString();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
        var keepAliveConnection = new SqliteConnection(connectionString);

        try
        {
            await keepAliveConnection.OpenAsync();
            await using var context = new AppDbContext(options);
            await context.Database.MigrateAsync();
            return new TestDatabase(options, keepAliveConnection);
        }
        catch
        {
            await keepAliveConnection.DisposeAsync();
            throw;
        }
    }

    internal static string CreateConnectionString() => new SqliteConnectionStringBuilder
    {
        DataSource = $"wowahstats-tests-{Guid.NewGuid():N}",
        Mode = SqliteOpenMode.Memory,
        Cache = SqliteCacheMode.Shared,
        ForeignKeys = true,
        Pooling = false
    }.ToString();

    public sealed class TestDatabase(DbContextOptions<AppDbContext> options, SqliteConnection keepAliveConnection)
        : IAsyncDisposable
    {
        public AppDbContext CreateDbContext() => new(options);

        public ValueTask DisposeAsync() => keepAliveConnection.DisposeAsync();
    }
}
