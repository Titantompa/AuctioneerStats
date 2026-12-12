using Core.Data;
using Core.Data.Entities;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace WoWAHStats.Services;

public sealed record ItemStats(int ItemId, decimal MinimumUnitPriceCopper, decimal TotalUnitsAvailable,
    ScreenerSlotStatCache Screener);

public sealed class LiquidityDepthOptions
{
    public int MaxLevels { get; set; } = 25;
}

public interface IArbitrageAnalyticsService
{
    Task<IReadOnlyList<LiquidityLevel>> GetLiquidityDepthAsync(string region, int houseId, int itemId,
        CancellationToken cancellationToken);

    Task<ItemTimeSlotStatCache?> GetSlotAsync(string region, int houseId, int itemId, UtcSlot slot,
        CancellationToken cancellationToken);

    Task<ScreenerSlotStatCache?> GetScreenerAsync(string region, int houseId, int itemId, UtcSlot bounds,
        CancellationToken cancellationToken);

    Task<ScreenerSlotStatCache?> GetScreenerAsync(string region, int houseId, int itemId, TimeSpan lookback,
        CancellationToken cancellationToken);

    Task<ItemStats?> GetItemStatsAsync(string region, int houseId, int itemId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ItemStats>> GetItemStatsAsync(string region, int houseId, IReadOnlyList<int> itemIds,
        CancellationToken cancellationToken);
}

public sealed class ArbitrageAnalyticsService(IDbContextFactory<AppDbContext> contexts,
    IOptions<LiquidityDepthOptions> liquidity) : IArbitrageAnalyticsService
{
    public async Task<IReadOnlyList<LiquidityLevel>> GetLiquidityDepthAsync(string region, int houseId, int itemId,
        CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var observations = await LatestEligibleSnapshot(db, region, houseId, itemId)
            .SelectMany(s => s.Observations.Where(o => o.ItemId == itemId))
            .ToListAsync(cancellationToken);
        return CommodityStatistics.CalculateLiquidityDepth(observations, liquidity.Value.MaxLevels);
    }

    public async Task<ItemTimeSlotStatCache?> GetSlotAsync(string region, int houseId, int itemId, UtcSlot slot,
        CancellationToken cancellationToken)
    {
        ValidateBounds(slot);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // SQLite takes the write lock at BEGIN. Resolve, read, and populate under the same lock as
        // imports and retention so no writer can invalidate the inputs while a result is materialized.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var cached = await db.ItemTimeSlotStatCache.AsNoTracking().SingleOrDefaultAsync(row =>
            row.Region == region && row.HouseId == houseId && row.ItemId == itemId
            && row.StartUtc == slot.StartUtc && row.EndUtc == slot.EndUtc, cancellationToken);
        if (cached is not null)
            return cached;

        var snapshots = EligibleSnapshots(db, region, houseId, itemId).Where(snapshot =>
            (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) >= slot.StartUtc
            && (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) < slot.EndUtc);
        var history = await ReadStatisticsAsync(snapshots, region, houseId, itemId, cancellationToken);
        var stats = CommodityStatistics.CalculateSlots(history, [slot]).SingleOrDefault();
        if (stats is null)
            return null;

        var row = new ItemTimeSlotStatCache
        {
            Region = region,
            HouseId = houseId,
            ItemId = itemId,
            StartUtc = slot.StartUtc,
            EndUtc = slot.EndUtc,
            MinimumUnitPriceCopper = WholeCopper(stats.MinimumUnitPrice),
            P5UnitPriceCopper = WholeCopper(stats.P5UnitPrice),
            P25UnitPriceCopper = WholeCopper(stats.P25UnitPrice),
            MedianUnitPriceCopper = WholeCopper(stats.MedianUnitPrice),
            SnapshotCount = stats.SnapshotCount,
            AvgListedUnits = (double)stats.AverageListedUnits
        };
        db.ItemTimeSlotStatCache.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return row;
    }

    public async Task<ScreenerSlotStatCache?> GetScreenerAsync(string region, int houseId, int itemId, UtcSlot bounds,
        CancellationToken cancellationToken)
    {
        ValidateBounds(bounds);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await ReadOrAddScreenerAsync(db, region, houseId, itemId, bounds, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<ScreenerSlotStatCache?> GetScreenerAsync(string region, int houseId, int itemId, TimeSpan lookback,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lookback, TimeSpan.Zero);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var timestamps = EligibleSnapshots(db, region, houseId, itemId)
            .Select(snapshot => (DateTime?)(snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc));
        var latest = await timestamps.MaxAsync(cancellationToken);
        if (latest is null)
            return null;

        var anchorUtc = DateTime.SpecifyKind(latest.Value, DateTimeKind.Utc);
        UtcSlot bounds;
        if (lookback == TimeSpan.Zero)
        {
            var earliest = await timestamps.MinAsync(cancellationToken);
            bounds = new UtcSlot(DateTime.SpecifyKind(earliest!.Value, DateTimeKind.Utc), anchorUtc);
        }
        else
        {
            bounds = ResolveLookback(anchorUtc, lookback);
        }

        var result = await ReadOrAddScreenerAsync(db, region, houseId, itemId, bounds, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<ItemStats?> GetItemStatsAsync(string region, int houseId, int itemId,
        CancellationToken cancellationToken)
    {
        var results = await GetItemStatsAsync(region, houseId, [itemId], cancellationToken);
        return results.SingleOrDefault();
    }

    public async Task<IReadOnlyList<ItemStats>> GetItemStatsAsync(string region, int houseId, IReadOnlyList<int> itemIds,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (itemIds.Count == 0)
            return [];

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var results = new List<ItemStats>();
        foreach (var itemId in itemIds.Distinct())
        {
            var snapshots = LatestEligibleSnapshot(db, region, houseId, itemId);
            var history = await ReadStatisticsAsync(snapshots, region, houseId, itemId, cancellationToken);
            var latest = history.SingleOrDefault();
            if (latest is null)
                continue;

            var bounds = ResolveLookback(latest.SnapshotUtc, TimeSpan.FromDays(7));
            var screener = await ReadOrAddScreenerAsync(db, region, houseId, itemId, bounds, cancellationToken)
                ?? throw new InvalidOperationException($"Missing screener statistics for item {itemId} in {region} house {houseId}.");
            results.Add(new ItemStats(itemId, latest.MinimumUnitPrice, latest.TotalListedUnits, screener));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return results;
    }

    private static UtcSlot ResolveLookback(DateTime anchorUtc, TimeSpan lookback)
    {
        var endUtc = lookback.TotalDays switch
        {
            7 or 30 => anchorUtc.Date.AddDays(1),
            1 => anchorUtc.Date.AddHours(anchorUtc.Hour + 1),
            _ => anchorUtc
        };
        return new UtcSlot(endUtc - lookback, endUtc);
    }

    private static async Task<ScreenerSlotStatCache?> ReadOrAddScreenerAsync(AppDbContext db, string region,
        int houseId, int itemId, UtcSlot bounds, CancellationToken cancellationToken)
    {
        var cached = await db.ScreenerSlotStatCache.AsNoTracking().SingleOrDefaultAsync(row =>
            row.Region == region && row.HouseId == houseId && row.ItemId == itemId
            && row.StartUtc == bounds.StartUtc && row.EndUtc == bounds.EndUtc, cancellationToken);
        if (cached is not null)
            return cached;

        var snapshots = EligibleSnapshots(db, region, houseId, itemId).Where(snapshot =>
            (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) >= bounds.StartUtc
            && (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) <= bounds.EndUtc);
        var history = await ReadStatisticsAsync(snapshots, region, houseId, itemId, cancellationToken);
        if (history.Count == 0)
            return null;

        var hourlyP5 = CommodityStatistics.CalculateHourlyP5(history).ToArray();
        var low = hourlyP5.Min();
        var high = hourlyP5.Max();
        var row = new ScreenerSlotStatCache
        {
            Region = region,
            HouseId = houseId,
            ItemId = itemId,
            StartUtc = bounds.StartUtc,
            EndUtc = bounds.EndUtc,
            LowestHourlyP5Copper = WholeCopper(low),
            HighestHourlyP5Copper = WholeCopper(high),
            SpreadPercentage = low > 0 ? (high - low) / low * 100 : null
        };
        db.ScreenerSlotStatCache.Add(row);
        return row;
    }

    private static IQueryable<CommoditySnapshot> LatestEligibleSnapshot(AppDbContext db, string region,
        int houseId, int itemId) =>
        EligibleSnapshots(db, region, houseId, itemId)
            .OrderByDescending(snapshot => snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc)
            .ThenByDescending(snapshot => snapshot.Id)
            .Take(1);

    private static IQueryable<CommoditySnapshot> EligibleSnapshots(AppDbContext db, string region, int houseId,
        int itemId) =>
        db.CommoditySnapshots.AsNoTracking().Where(snapshot => snapshot.Region == region && snapshot.HouseId == houseId
            && snapshot.Observations.Any(level => level.ItemId == itemId && level.UnitPriceCopper > 0 && level.Quantity > 0));

    private static async Task<IReadOnlyList<CommoditySnapshotStatistics>> ReadStatisticsAsync(
        IQueryable<CommoditySnapshot> snapshots, string region, int houseId, int itemId, CancellationToken cancellationToken)
    {
        var history = await snapshots.Include(snapshot => snapshot.Observations.Where(level =>
            level.ItemId == itemId && level.UnitPriceCopper > 0 && level.Quantity > 0)).ToListAsync(cancellationToken);
        return CommodityStatistics.CalculateSnapshots(history, history.SelectMany(snapshot => snapshot.Observations),
            region, houseId, itemId);
    }

    private static void ValidateBounds(UtcSlot bounds)
    {
        if (bounds.StartUtc.Kind != DateTimeKind.Utc || bounds.EndUtc.Kind != DateTimeKind.Utc
            || bounds.EndUtc < bounds.StartUtc)
            throw new ArgumentException("Expected UTC bounds with the end at or after the start.", nameof(bounds));
    }

    private static long WholeCopper(decimal price) => (long)Math.Round(price, 0, MidpointRounding.ToPositiveInfinity);
}
