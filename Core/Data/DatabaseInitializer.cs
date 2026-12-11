using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Core.Data;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(AppDbContext context, CancellationToken cancellationToken)
    {
        var database = context.Database;
        var connection = new SqliteConnectionStringBuilder(database.GetDbConnection().ConnectionString);
        if (connection.Mode == SqliteOpenMode.Memory || connection.DataSource == ":memory:")
        {
            // SQLite does not support WAL for in-memory databases.
            await database.MigrateAsync(cancellationToken);
            return;
        }

        var databasePath = database.GetDbConnection().DataSource;
        await ValidateMigrationHistoryAsync(databasePath, database.GetMigrations(), cancellationToken);

        await database.MigrateAsync(cancellationToken);
        await database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = database.GetDbConnection().CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL;";
            var mode = await command.ExecuteScalarAsync(cancellationToken);
            if (!string.Equals(mode as string, "wal", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Could not enable WAL for SQLite database '{databasePath}'.");
            }
        }
        finally
        {
            await database.CloseConnectionAsync();
        }
    }

    private static async Task ValidateMigrationHistoryAsync(
        string databasePath, IEnumerable<string> supportedMigrations, CancellationToken cancellationToken)
    {
        if (!File.Exists(databasePath))
        {
            return;
        }

        var readOnlyConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };
        await using var connection = new SqliteConnection(readOnlyConnectionString.ToString());
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var readOnlyContext = new AppDbContext(options);
        var appliedMigrations = (await readOnlyContext.Database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();

        if (!appliedMigrations.SequenceEqual(supportedMigrations.Take(appliedMigrations.Length))
            || (appliedMigrations.Length == 0 && await HasUntrackedSchemaAsync(connection, cancellationToken)))
        {
            throw new InvalidOperationException(
                $"SQLite database '{databasePath}' does not match the supported migration chain.");
        }
    }

    private static async Task<bool> HasUntrackedSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM sqlite_schema
                WHERE name NOT GLOB 'sqlite_*'
                  AND name NOT IN ('__EFMigrationsHistory', '__EFMigrationsLock')
            );
            """;
        return await command.ExecuteScalarAsync(cancellationToken) is 1L;
    }
}
