using Microsoft.EntityFrameworkCore;

namespace AuctioneerStats.Data;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(AppDbContext context, CancellationToken cancellationToken = default)
    {
        var database = context.Database;
        var applied = (await database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();
        if (!applied.SequenceEqual(database.GetMigrations().Take(applied.Length)))
        {
            throw new InvalidOperationException(
                "The database migration history does not match the supported migration chain. The existing database was preserved.");
        }

        await database.MigrateAsync(cancellationToken);
        await database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
    }
}
