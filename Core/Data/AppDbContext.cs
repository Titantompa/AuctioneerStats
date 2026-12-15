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
    public DbSet<AuctionHouse> AuctionHouses => Set<AuctionHouse>();
    public DbSet<CommoditySnapshot> CommoditySnapshots => Set<CommoditySnapshot>();
    public DbSet<CommodityObservation> CommodityObservations => Set<CommodityObservation>();
    public DbSet<ItemTimeSlotStatCache> ItemTimeSlotStatCache => Set<ItemTimeSlotStatCache>();
    public DbSet<ScreenerSlotStatCache> ScreenerSlotStatCache => Set<ScreenerSlotStatCache>();
    public DbSet<AuctionImportCycle> AuctionImportCycles => Set<AuctionImportCycle>();
    public DbSet<AuctionHouseImport> AuctionHouseImports => Set<AuctionHouseImport>();
    public DbSet<BattleNetItem> BattleNetItems => Set<BattleNetItem>();
    public DbSet<BattleNetItemClass> BattleNetItemClasses => Set<BattleNetItemClass>();
    public DbSet<BattleNetItemSubclass> BattleNetItemSubclasses => Set<BattleNetItemSubclass>();
    public DbSet<BattleNetMedia> BattleNetMedia => Set<BattleNetMedia>();
    public DbSet<BattleNetProfessionIndex> BattleNetProfessionIndexes => Set<BattleNetProfessionIndex>();
    public DbSet<BattleNetProfession> BattleNetProfessions => Set<BattleNetProfession>();
    public DbSet<BattleNetSkillTier> BattleNetSkillTiers => Set<BattleNetSkillTier>();
    public DbSet<BattleNetSkillTierRecipe> BattleNetSkillTierRecipes => Set<BattleNetSkillTierRecipe>();
    public DbSet<BattleNetRecipe> BattleNetRecipes => Set<BattleNetRecipe>();
    public DbSet<BattleNetRecipeItem> BattleNetRecipeItems => Set<BattleNetRecipeItem>();
    public DbSet<BattleNetCraftingRetry> BattleNetCraftingRetries => Set<BattleNetCraftingRetry>();
    public DbSet<RecipeProfitCache> RecipeProfitCache => Set<RecipeProfitCache>();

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

        modelBuilder.Entity<AuctionHouse>().HasKey(house => new { house.Region, house.HouseId });

        var snapshots = modelBuilder.Entity<CommoditySnapshot>();
        snapshots.Property(snapshot => snapshot.DownloadedUtc).HasConversion(utc);
        snapshots.Property(snapshot => snapshot.UpstreamSnapshotUtc).HasConversion(utc);
        snapshots.HasIndex(snapshot => new { snapshot.Region, snapshot.HouseId, snapshot.DownloadedUtc });
        snapshots.HasIndex(snapshot => snapshot.DownloadedUtc);
        snapshots.HasOne<AuctionHouse>().WithMany().HasForeignKey(snapshot => new { snapshot.Region, snapshot.HouseId })
            .OnDelete(DeleteBehavior.Restrict);
        snapshots.HasMany(snapshot => snapshot.Observations).WithOne().HasForeignKey(entry => entry.SnapshotId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<CommodityObservation>()
            .HasKey(entry => new { entry.SnapshotId, entry.ItemId, entry.UnitPriceCopper });

        var itemSlots = modelBuilder.Entity<ItemTimeSlotStatCache>();
        itemSlots.Property(slot => slot.StartUtc).HasConversion(utc);
        itemSlots.Property(slot => slot.EndUtc).HasConversion(utc);
        itemSlots.HasIndex(slot => new { slot.Region, slot.HouseId, slot.ItemId, slot.StartUtc, slot.EndUtc }).IsUnique();
        itemSlots.HasOne<AuctionHouse>().WithMany().HasForeignKey(slot => new { slot.Region, slot.HouseId })
            .OnDelete(DeleteBehavior.Restrict);

        var screenerSlots = modelBuilder.Entity<ScreenerSlotStatCache>();
        screenerSlots.Property(slot => slot.StartUtc).HasConversion(utc);
        screenerSlots.Property(slot => slot.EndUtc).HasConversion(utc);
        screenerSlots.HasIndex(slot => new { slot.Region, slot.HouseId, slot.ItemId, slot.StartUtc, slot.EndUtc }).IsUnique();
        screenerSlots.HasOne<AuctionHouse>().WithMany().HasForeignKey(slot => new { slot.Region, slot.HouseId })
            .OnDelete(DeleteBehavior.Restrict);

        var items = modelBuilder.Entity<BattleNetItem>();
        items.HasKey(item => new { item.Namespace, item.Locale, item.ItemId });
        items.Property(item => item.DownloadedUtc).HasConversion(utc);
        items.Property(item => item.PricingCheckedUtc).HasConversion(utc);
        items.HasIndex(item => item.DownloadedUtc);

        var classes = modelBuilder.Entity<BattleNetItemClass>();
        classes.HasKey(c => new { c.Namespace, c.Locale, c.ClassId });
        classes.Property(c => c.DownloadedUtc).HasConversion(utc);
        classes.HasIndex(c => c.DownloadedUtc);
        classes.HasMany(c => c.Subclasses).WithOne()
            .HasForeignKey(s => new { s.Namespace, s.Locale, s.ClassId }).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<BattleNetItemSubclass>()
            .HasKey(s => new { s.Namespace, s.Locale, s.ClassId, s.SubclassId });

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

        ConfigureCraftingCatalog(modelBuilder, utc);
    }

    private static void ConfigureCraftingCatalog(ModelBuilder modelBuilder, ValueConverter<DateTime, DateTime> utc)
    {
        ConfigureDownload<BattleNetProfessionIndex>().HasKey(row => new { row.Namespace, row.Locale });
        var professions = ConfigureDownload<BattleNetProfession>();
        professions.HasKey(row => new { row.Namespace, row.Locale, row.ProfessionId });
        professions.HasMany(row => row.SkillTiers).WithOne()
            .HasForeignKey(row => new { row.Namespace, row.Locale, row.ProfessionId }).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<BattleNetDiscoveredSkillTier>()
            .HasKey(row => new { row.Namespace, row.Locale, row.ProfessionId, row.SkillTierId });

        var tiers = ConfigureDownload<BattleNetSkillTier>();
        tiers.HasKey(row => new { row.Namespace, row.Locale, row.ProfessionId, row.SkillTierId });
        tiers.HasMany(row => row.Recipes).WithOne()
            .HasForeignKey(row => new { row.Namespace, row.Locale, row.ProfessionId, row.SkillTierId })
            .OnDelete(DeleteBehavior.Cascade);
        var memberships = modelBuilder.Entity<BattleNetSkillTierRecipe>();
        memberships.HasKey(row => new { row.Namespace, row.Locale, row.ProfessionId, row.SkillTierId, row.RecipeId });
        memberships.HasIndex(row => new { row.Namespace, row.Locale, row.RecipeId });

        var recipes = ConfigureDownload<BattleNetRecipe>();
        recipes.HasKey(row => new { row.Namespace, row.Locale, row.RecipeId });
        recipes.HasMany(row => row.Items).WithOne()
            .HasForeignKey(row => new { row.Namespace, row.Locale, row.RecipeId }).OnDelete(DeleteBehavior.Cascade);
        var recipeItems = modelBuilder.Entity<BattleNetRecipeItem>();
        recipeItems.HasKey(row => new { row.Namespace, row.Locale, row.RecipeId, row.Position });
        recipeItems.HasIndex(row => new { row.Namespace, row.Locale, row.ItemId });

        var retries = modelBuilder.Entity<BattleNetCraftingRetry>();
        retries.HasKey(row => new { row.Namespace, row.Locale, row.Resource });
        retries.Property(row => row.AttemptedUtc).HasConversion(utc);
        retries.Property(row => row.RetryAfterUtc).HasConversion(utc);
        retries.HasIndex(row => row.AttemptedUtc);

        var profit = modelBuilder.Entity<RecipeProfitCache>();
        profit.Property(row => row.CalculatedUtc).HasConversion(utc);
        profit.HasIndex(row => row.CalculatedUtc);
        profit.HasIndex(row => new { row.Namespace, row.Locale, row.RecipeId, row.Region, row.HouseId, row.ViewKey })
            .IsUnique();
        profit.HasOne<BattleNetRecipe>().WithMany()
            .HasForeignKey(row => new { row.Namespace, row.Locale, row.RecipeId }).OnDelete(DeleteBehavior.Cascade);
        profit.HasOne<AuctionHouse>().WithMany()
            .HasForeignKey(row => new { row.Region, row.HouseId }).OnDelete(DeleteBehavior.Cascade);
        profit.HasMany(row => row.Intervals).WithOne().HasForeignKey(row => row.CacheId).OnDelete(DeleteBehavior.Cascade);
        profit.HasMany(row => row.Items).WithOne().HasForeignKey(row => row.CacheId).OnDelete(DeleteBehavior.Cascade);
        var intervals = modelBuilder.Entity<RecipeProfitInterval>();
        intervals.HasKey(row => new { row.CacheId, row.StartUtc });
        intervals.Property(row => row.StartUtc).HasConversion(utc);
        intervals.Property(row => row.EndUtc).HasConversion(utc);
        modelBuilder.Entity<RecipeProfitItem>().HasKey(row => new { row.CacheId, row.ItemId });

        Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> ConfigureDownload<T>()
            where T : class, IBattleNetCraftingDownload
        {
            var entity = modelBuilder.Entity<T>();
            entity.Property(row => row.DownloadedUtc).HasConversion(utc);
            entity.Property(row => row.LastModifiedUtc).HasConversion(utc);
            entity.HasIndex(row => row.DownloadedUtc);
            return entity;
        }
    }
}
