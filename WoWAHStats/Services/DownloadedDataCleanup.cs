using Core.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

public sealed class DownloadedDataCleanup(
    IDbContextFactory<AppDbContext> contexts,
    TimeProvider clock,
    ILogger<DownloadedDataCleanup> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = DownloadedDataRetention.CleanupInterval;
    private DateTimeOffset _firstScheduledRun;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        _firstScheduledRun = clock.GetUtcNow() + Interval;
        await PurgeAsync(_firstScheduledRun, cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextRun = _firstScheduledRun;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = nextRun - clock.GetUtcNow();
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, clock, stoppingToken);
            }

            nextRun = clock.GetUtcNow() + Interval;
            try
            {
                await PurgeAsync(nextRun, stoppingToken);
            }
            catch (SqliteException error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "Downloaded data cleanup failed. The next run is scheduled for {NextRunUtc}.", nextRun);
            }
        }
    }

    private async Task PurgeAsync(DateTimeOffset nextRun, CancellationToken cancellationToken)
    {
        var cutoff = nextRun - DownloadedDataRetention.Lifetime;
        var cutoffUtc = cutoff.UtcDateTime;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.AuctionHouseIndexes.Where(index => index.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        var expiringSnapshots = db.CommoditySnapshots.Where(snapshot => snapshot.DownloadedUtc <= cutoffUtc);
        await AuctionStatisticsInvalidation.ForExpiryAsync(db, expiringSnapshots, cancellationToken);
        await expiringSnapshots.ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetItems.Where(item => item.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetItems.Where(item => item.PricingCheckedUtc <= cutoffUtc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.PurchasePriceCopper, (long?)null)
                .SetProperty(item => item.PurchaseQuantity, (long?)null)
                .SetProperty(item => item.SellPriceCopper, (long?)null)
                .SetProperty(item => item.PricingCheckedUtc, (DateTime?)null), cancellationToken);
        await db.RecipeProfitCache.Where(view => view.CalculatedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetItemClasses.Where(c => c.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetMedia.Where(media => media.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetProfessionIndexes.Where(index => index.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetProfessions.Where(profession => profession.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetSkillTiers.Where(tier => tier.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetRecipes.Where(recipe => recipe.DownloadedUtc <= cutoffUtc
            || !db.BattleNetSkillTierRecipes.Any(membership => membership.Namespace == recipe.Namespace
                && membership.Locale == recipe.Locale && membership.RecipeId == recipe.RecipeId)
            || recipe.Items.Any(row => !db.BattleNetItems.Any(item => item.Namespace == row.Namespace
                && item.Locale == row.Locale && item.ItemId == row.ItemId)))
            .ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetCraftingRetries.Where(retry => retry.AttemptedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.AuctionImportCycles.Where(cycle => cycle.StartedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        // SQLite stores these DateTimeOffset values as UTC text. EF cannot translate their range comparisons.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM AuditEvent WHERE TimestampUtc <= {cutoff}", cancellationToken);

        var emptyHouses = db.AuctionHouses.Where(house => !db.CommoditySnapshots.Any(snapshot =>
            snapshot.Region == house.Region && snapshot.HouseId == house.HouseId));
        await db.ItemTimeSlotStatCache.Where(slot => emptyHouses.Any(house =>
            house.Region == slot.Region && house.HouseId == slot.HouseId)).ExecuteDeleteAsync(cancellationToken);
        await db.ScreenerSlotStatCache.Where(slot => emptyHouses.Any(house =>
            house.Region == slot.Region && house.HouseId == slot.HouseId)).ExecuteDeleteAsync(cancellationToken);
        await emptyHouses.ExecuteDeleteAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }
}
