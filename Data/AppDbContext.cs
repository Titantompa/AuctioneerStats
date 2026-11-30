using Microsoft.EntityFrameworkCore;

namespace AuctioneerStats.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    // No DbSet properties yet - empty baseline per Step 1 requirements

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // No initial migrations needed yet
    }
}
