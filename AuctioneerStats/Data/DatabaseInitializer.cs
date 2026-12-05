using Microsoft.EntityFrameworkCore;

namespace AuctioneerStats.Data;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(AppDbContext context, CancellationToken cancellationToken = default)
    {
        var database = context.Database;
        if ((await database.GetPendingMigrationsAsync(cancellationToken)).Any())
        {
            // Validate the migration snapshot before replacing the database.
            if (database.HasPendingModelChanges())
            {
                throw new InvalidOperationException("Create a migration for the current model before replacing the database.");
            }

            await database.EnsureDeletedAsync(cancellationToken);
        }

        await database.MigrateAsync(cancellationToken);
        await database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
    }
}
