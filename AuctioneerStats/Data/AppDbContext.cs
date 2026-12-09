using AuctioneerStats.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AuctioneerStats.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    private static readonly ValueConverter<DateTime, DateTime> UtcDateTime = new(
        value => NormalizeUtc(value),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

    internal static DateTime NormalizeUtc(DateTime value) => value.Kind == DateTimeKind.Local
        ? value.ToUniversalTime()
        : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public DbSet<Faction> Factions => Set<Faction>();
    public DbSet<ImportedFile> ImportedFiles => Set<ImportedFile>();
    public DbSet<FactionScanCoverage> FactionScanCoverages => Set<FactionScanCoverage>();
    public DbSet<AuctionEntry> AuctionEntries => Set<AuctionEntry>();
    public DbSet<ItemData> ItemData => Set<ItemData>();
    public DbSet<ImportedItemDatabase> ImportedItemDatabases => Set<ImportedItemDatabase>();
    public DbSet<ItemTimeSlotStatCache> ItemTimeSlotStatCaches => Set<ItemTimeSlotStatCache>();
    public DbSet<ScreenerSlotStatCache> ScreenerSlotStatCaches => Set<ScreenerSlotStatCache>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Faction>(entity =>
        {
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Factions_Name", "\"Name\" IN ('_Alliance', '_Neutral', '_Horde')"));
            entity.Property(faction => faction.Name).IsRequired();
            entity.HasIndex(faction => faction.Name).IsUnique();
        });

        modelBuilder.Entity<ImportedFile>(entity =>
        {
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ImportedFiles_FileHash", "\"FileHash\" IS NULL AND \"Succeeded\" = 0 OR " +
                "\"FileHash\" IS NOT NULL AND length(\"FileHash\") = 64 AND \"FileHash\" NOT GLOB '*[^0-9A-F]*'"));
            entity.Property(file => file.FileHash).HasMaxLength(64);
            entity.Property(file => file.OriginalFileName).IsRequired();
            entity.Property(file => file.ImportedAt).HasConversion(UtcDateTime);
            entity.Property(file => file.EarliestScannedAt).HasConversion(UtcDateTime);
            entity.Property(file => file.LatestScannedAt).HasConversion(UtcDateTime);
            entity.HasIndex(file => file.FileHash).IsUnique().HasFilter("\"Succeeded\" = 1");
        });

        modelBuilder.Entity<FactionScanCoverage>(entity =>
        {
            entity.HasKey(coverage => new { coverage.FactionId, coverage.ImportedFileId });
            entity.HasOne(coverage => coverage.Faction).WithMany()
                .HasForeignKey(coverage => coverage.FactionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(coverage => coverage.ImportedFile).WithMany()
                .HasForeignKey(coverage => coverage.ImportedFileId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuctionEntry>(entity =>
        {
            entity.Property(entry => entry.ItemName).IsRequired();
            entity.Property(entry => entry.ScannedTimestamp).HasConversion(UtcDateTime);
            entity.Property(entry => entry.LastScannedTimestamp).HasConversion(UtcDateTime);

            entity.HasOne(entry => entry.Faction).WithMany()
                .HasForeignKey(entry => entry.FactionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(entry => entry.ImportedFile).WithMany()
                .HasForeignKey(entry => entry.ImportedFileId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(entry => entry.ItemData).WithMany()
                .HasForeignKey(entry => entry.ItemDataId).OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(entry => entry.ItemType);
            entity.HasIndex(entry => entry.Price);
            entity.HasIndex(entry => entry.ScannedTimestamp);
            entity.HasIndex(entry => entry.LastScannedTimestamp);
            entity.HasIndex(entry => entry.Quantity);
            entity.HasIndex(entry => new { entry.FactionId, entry.ItemId, entry.LastScannedTimestamp });
        });

        modelBuilder.Entity<ItemData>(entity =>
        {
            entity.HasKey(item => item.ItemId);
            entity.Property(item => item.ItemId).ValueGeneratedNever();
            entity.Property(item => item.Name).IsRequired();
        });

        modelBuilder.Entity<ImportedItemDatabase>(entity =>
        {
            entity.HasKey(import => import.Fingerprint);
            entity.Property(import => import.Timestamp).HasConversion(UtcDateTime);
        });

        modelBuilder.Entity<ItemTimeSlotStatCache>(entity =>
        {
            entity.Property(slot => slot.StartUtc).HasConversion(UtcDateTime);
            entity.Property(slot => slot.EndUtc).HasConversion(UtcDateTime);

            entity.HasOne(slot => slot.Faction).WithMany()
                .HasForeignKey(slot => slot.FactionId).OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(slot => new { slot.FactionId, slot.ItemId, slot.StartUtc, slot.EndUtc }).IsUnique();
        });

        modelBuilder.Entity<ScreenerSlotStatCache>(entity =>
        {
            entity.Property(slot => slot.StartUtc).HasConversion(UtcDateTime);
            entity.Property(slot => slot.EndUtc).HasConversion(UtcDateTime);

            entity.HasOne(slot => slot.Faction).WithMany()
                .HasForeignKey(slot => slot.FactionId).OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(slot => new { slot.FactionId, slot.ItemId, slot.StartUtc, slot.EndUtc }).IsUnique();
        });
    }
}
