using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Core.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<BattleNetUser> BattleNetUsers => Set<BattleNetUser>();
    public DbSet<BattleNetUserDomain> BattleNetUserDomains => Set<BattleNetUserDomain>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<AuctionHouseIndex> AuctionHouseIndexes => Set<AuctionHouseIndex>();
    public DbSet<CommoditySnapshot> CommoditySnapshots => Set<CommoditySnapshot>();
    public DbSet<CommodityObservation> CommodityObservations => Set<CommodityObservation>();
    public DbSet<AuctionImportCycle> AuctionImportCycles => Set<AuctionImportCycle>();
    public DbSet<AuctionHouseImport> AuctionHouseImports => Set<AuctionHouseImport>();
    public DbSet<BattleNetItem> BattleNetItems => Set<BattleNetItem>();
    public DbSet<BattleNetMedia> BattleNetMedia => Set<BattleNetMedia>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var users = modelBuilder.Entity<BattleNetUser>();
        users.ToTable("BattleNetUser");
        users.HasKey(user => user.Id);
        users.Property(user => user.Id).IsRequired().HasColumnType("TEXT").ValueGeneratedNever();

        var domains = modelBuilder.Entity<BattleNetUserDomain>();
        domains.ToTable("BattleNetUserDomains");
        domains.HasKey(domain => new { domain.UserId, domain.Region, domain.Ruleset });
        domains.HasIndex(domain => new { domain.Region, domain.Ruleset });
        domains.HasOne<BattleNetUser>().WithMany().HasForeignKey(domain => domain.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        var auditEvents = modelBuilder.Entity<AuditEvent>();
        auditEvents.ToTable("AuditEvent");
        auditEvents.Property(entry => entry.TimestampUtc)
            .HasConversion(value => value.ToUniversalTime(), value => value.ToUniversalTime());

        var utc = new ValueConverter<DateTime, DateTime>(
            value => value.ToUniversalTime(), value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        var indexes = modelBuilder.Entity<AuctionHouseIndex>();
        indexes.Property(index => index.DownloadedUtc).HasConversion(utc);
        indexes.HasIndex(index => new { index.Region, index.Ruleset, index.DownloadedUtc });
        indexes.HasIndex(index => index.DownloadedUtc);
        indexes.HasMany(index => index.Houses).WithOne().HasForeignKey(house => house.IndexId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AuctionHouseIndexEntry>().HasKey(house => new { house.IndexId, house.HouseId });

        var snapshots = modelBuilder.Entity<CommoditySnapshot>();
        snapshots.Property(snapshot => snapshot.DownloadedUtc).HasConversion(utc);
        snapshots.Property(snapshot => snapshot.UpstreamSnapshotUtc).HasConversion(utc);
        snapshots.HasIndex(snapshot => new { snapshot.Region, snapshot.HouseId, snapshot.DownloadedUtc });
        snapshots.HasIndex(snapshot => snapshot.DownloadedUtc);
        snapshots.HasMany(snapshot => snapshot.Observations).WithOne().HasForeignKey(entry => entry.SnapshotId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<CommodityObservation>()
            .HasKey(entry => new { entry.SnapshotId, entry.ItemId, entry.UnitPriceCopper });

        var items = modelBuilder.Entity<BattleNetItem>();
        items.HasKey(item => new { item.Namespace, item.Locale, item.ItemId });
        items.Property(item => item.DownloadedUtc).HasConversion(utc);
        items.HasIndex(item => item.DownloadedUtc);

        var media = modelBuilder.Entity<BattleNetMedia>();
        media.HasKey(entry => new { entry.Namespace, entry.Locale, entry.MediaType, entry.MediaId });
        media.Property(entry => entry.DownloadedUtc).HasConversion(utc);
        media.HasIndex(entry => entry.DownloadedUtc);

        var cycles = modelBuilder.Entity<AuctionImportCycle>();
        cycles.Property(cycle => cycle.StartedUtc).HasConversion(utc);
        cycles.Property(cycle => cycle.FinishedUtc).HasConversion(utc);
        cycles.HasIndex(cycle => new { cycle.StartedUtc, cycle.Id });
        cycles.HasMany(cycle => cycle.Houses).WithOne().HasForeignKey(house => house.CycleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
