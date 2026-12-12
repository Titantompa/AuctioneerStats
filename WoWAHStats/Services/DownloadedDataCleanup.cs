using Core.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

public sealed class DownloadedDataCleanup(
    IDbContextFactory<AppDbContext> contexts,
    TimeProvider clock,
    ILogger<DownloadedDataCleanup> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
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
        var cutoff = nextRun.AddDays(-30);
        var cutoffUtc = cutoff.UtcDateTime;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.AuctionHouseIndexes.Where(index => index.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.CommoditySnapshots.Where(snapshot => snapshot.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetItems.Where(item => item.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.BattleNetMedia.Where(media => media.DownloadedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        await db.AuctionImportCycles.Where(cycle => cycle.StartedUtc <= cutoffUtc).ExecuteDeleteAsync(cancellationToken);
        // SQLite stores these DateTimeOffset values as UTC text. EF cannot translate their range comparisons.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM AuditEvent WHERE TimestampUtc <= {cutoff}", cancellationToken);

        await db.AuctionHouses.Where(house =>
            !db.CommoditySnapshots.Any(snapshot => snapshot.Region == house.Region && snapshot.HouseId == house.HouseId)
            && !db.ItemTimeSlotStatCache.Any(slot => slot.Region == house.Region && slot.HouseId == house.HouseId)
            && !db.ScreenerSlotStatCache.Any(slot => slot.Region == house.Region && slot.HouseId == house.HouseId))
            .ExecuteDeleteAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }
}
