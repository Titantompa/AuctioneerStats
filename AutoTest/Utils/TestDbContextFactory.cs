using AuctioneerStats.Data;
using Microsoft.EntityFrameworkCore;

namespace AutoTest.Utils;

[CollectionDefinition("DatabaseTests")]
public sealed class DatabaseTestCollection : ICollectionFixture<TestDbContextFactory>;

public sealed class TestDbContextFactory
{
    public async Task<AppDbContext> CreateAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:;Foreign Keys=True")
            .Options;
        var context = new AppDbContext(options);

        try
        {
            await context.Database.OpenConnectionAsync();
            await context.Database.MigrateAsync();
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }
}
