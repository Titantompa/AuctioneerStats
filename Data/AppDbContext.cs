using Microsoft.EntityFrameworkCore;
using AuctioneerStats.Data.Entities;

namespace AuctioneerStats.Data;

public class AppDbContext : DbContext
{
    public DbSet<Faction> Factions => Set<Faction>();
    public DbSet<ImportedFile> ImportedFiles => Set<ImportedFile>();
    public DbSet<AuctionEntry> AuctionEntries => Set<AuctionEntry>();

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Configure Faction with unique index on Name
        modelBuilder.Entity<Faction>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
            entity.HasIndex(e => e.Name).IsUnique();
        });

        // Configure ImportedFile with unique index on FileHash
        modelBuilder.Entity<ImportedFile>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.FileHash).IsRequired().HasMaxLength(64);
            entity.Property(e => e.OriginalFileName).IsRequired().HasMaxLength(500);
            entity.HasIndex(e => e.FileHash).IsUnique();
        });

        // Configure AuctionEntry with required indexes
        modelBuilder.Entity<AuctionEntry>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ItemName).IsRequired().HasMaxLength(500);
            entity.Property(e => e.ItemType).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ItemSubType).IsRequired().HasMaxLength(100);

            // Foreign key relationships
            entity.HasOne(e => e.Faction)
                .WithMany()
                .HasForeignKey(e => e.FactionId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.ImportedFile)
                .WithMany(f => f.AuctionEntries)
                .HasForeignKey(e => e.ImportedFileId)
                .OnDelete(DeleteBehavior.Cascade);

            // Required indexes for fast analytics queries
            entity.HasIndex(e => e.ItemType).IsDescending();
            entity.HasIndex(e => e.Price).IsDescending();
            entity.HasIndex(e => e.ScannedAt).IsDescending();
            entity.HasIndex(e => e.Quantity).IsDescending();
            entity.HasIndex(e => new { e.FactionId, e.ItemId, e.ScannedAt });

            // JSON column for raw parsed tuple (optional but useful)
            entity.Property(e => e.RawJsonTuple).HasColumnName("RawJsonTuple").HasColumnType("TEXT");
        });
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            throw new InvalidOperationException("Connection string 'DefaultConnection' must be configured in appsettings.json");
        }

        // Enable WAL mode for SQLite concurrency using raw SQL - must be called after database creation
        Database.EnsureCreated();
    }
}
