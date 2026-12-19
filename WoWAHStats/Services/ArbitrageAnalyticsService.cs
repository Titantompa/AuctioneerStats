using System.Runtime.CompilerServices;
using Core.Data;
using Core.Data.Entities;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace WoWAHStats.Services;

public sealed record ItemStats(int ItemId, decimal MinimumUnitPriceCopper, decimal TotalUnitsAvailable,
    ScreenerSlotStatCache Screener);

public sealed record CraftingItemStats(long UnitPriceCopper, long LowestHourlyP5Copper, long HighestHourlyP5Copper,
    decimal? AverageListedUnits);

public sealed record CategoryItemStats(long? QuantityWeightedP5Copper, decimal? SpreadPercentage);

public sealed class LiquidityDepthOptions
{
    public int MaxLevels { get; set; } = 25;
}

public sealed record ScanHistory(DateTime FirstUtc, DateTime LastUtc, DateTime? LastEligibleUtc,
    bool SeenInLastThreeDays);

public interface IArbitrageAnalyticsService
{
    Task<ScanHistory?> GetHistoryAsync(string region, int houseId, int itemId, DateTime nowUtc,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<UtcSlot, ItemTimeSlotStatCache?>> GetSlotsAsync(string region, int houseId,
        int itemId, IReadOnlyCollection<UtcSlot> slots, CancellationToken cancellationToken);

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

    Task<IReadOnlyDictionary<int, CategoryItemStats>> GetCategoryItemStatsAsync(string region, int houseId,
        IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, CraftingItemStats>> GetCraftingItemStatsAsync(string region, int houseId,
        IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken,
        IReadOnlySet<int>? volumeItemIds = null);
}

public sealed class ArbitrageAnalyticsService(IDbContextFactory<AppDbContext> contexts,
    IOptions<LiquidityDepthOptions> liquidity, TimeProvider clock) : IArbitrageAnalyticsService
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

    public async Task<ScanHistory?> GetHistoryAsync(string region, int houseId, int itemId, DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var scans = await db.CommoditySnapshots
            .Where(s => s.Region == region && s.HouseId == houseId)
            .Select(s => new
            {
                Time = s.UpstreamSnapshotUtc ?? s.DownloadedUtc,
                Eligible = s.Observations.Any(o => o.ItemId == itemId && o.UnitPriceCopper > 0 && o.Quantity > 0)
            }).ToListAsync(cancellationToken);
        if (scans.Count == 0)
            return null;

        var eligible = scans.Where(s => s.Eligible).Select(s => (DateTime?)s.Time).ToArray();
        var cutoff = nowUtc.AddHours(-72);
        return new ScanHistory(scans.Min(s => s.Time), scans.Max(s => s.Time), eligible.Max(),
            eligible.Any(time => time >= cutoff && time <= nowUtc));
    }

    public async Task<ItemTimeSlotStatCache?> GetSlotAsync(string region, int houseId, int itemId, UtcSlot slot,
        CancellationToken cancellationToken) =>
        (await GetSlotsAsync(region, houseId, itemId, [slot], cancellationToken))[slot];

    public async Task<IReadOnlyDictionary<UtcSlot, ItemTimeSlotStatCache?>> GetSlotsAsync(string region, int houseId,
        int itemId, IReadOnlyCollection<UtcSlot> slots, CancellationToken cancellationToken)
    {
        var result = new Dictionary<UtcSlot, ItemTimeSlotStatCache?>();
        foreach (var slot in slots)
        {
            ValidateBounds(slot);
            result[slot] = null;
        }
        if (result.Count == 0)
            return result;

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // Hold one SQLite write lock across cache lookup and materialization, including concurrent imports/expiry.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var start = slots.Min(s => s.StartUtc);
        var end = slots.Max(s => s.EndUtc);
        var cache = db.ItemTimeSlotStatCache.AsNoTracking().Where(row =>
            row.Region == region && row.HouseId == houseId && row.ItemId == itemId
            && row.StartUtc >= start && row.StartUtc < end && row.EndUtc <= end);
        await ReadCacheAsync();
        var missing = result.Where(pair => pair.Value is null).Select(pair => pair.Key).ToArray();
        if (missing.Length == 0)
            return result;

        // Empty hours have no cache row. Check timestamps first so a warm view skips listing reads.
        var candidates = await EligibleSnapshots(db, region, houseId, itemId)
            .Where(s => (s.UpstreamSnapshotUtc ?? s.DownloadedUtc) >= start
                && (s.UpstreamSnapshotUtc ?? s.DownloadedUtc) < end)
            .Select(s => new { s.Id, Time = s.UpstreamSnapshotUtc ?? s.DownloadedUtc })
            .ToListAsync(cancellationToken);
        var ids = candidates.Where(s => missing.Any(slot => slot.StartUtc <= s.Time && s.Time < slot.EndUtc))
            .Select(s => s.Id).ToArray();
        if (ids.Length == 0)
            return result;

        var history = await ReadStatisticsAsync(db.CommoditySnapshots.AsNoTracking().Where(s => ids.Contains(s.Id)),
            region, houseId, itemId, cancellationToken);
        var summaries = CommodityStatistics.CalculateSlots(history, missing);
        await InsertSlotsAsync(db, region, houseId, itemId, summaries, cancellationToken);
        await ReadCacheAsync();
        await transaction.CommitAsync(cancellationToken);
        return result;

        async Task ReadCacheAsync()
        {
            foreach (var row in await cache.ToListAsync(cancellationToken))
            {
                var key = new UtcSlot(row.StartUtc, row.EndUtc);
                if (result.ContainsKey(key))
                    result[key] = row;
            }
        }
    }

    private static async Task InsertSlotsAsync(AppDbContext db, string region, int houseId, int itemId,
        IReadOnlyList<CommoditySlotStatistics> summaries, CancellationToken cancellationToken)
    {
        // SQLite's EF provider otherwise issues one INSERT per row. Keep each command below 999 parameters.
        foreach (var batch in summaries.Chunk(100))
        {
            var parameters = new List<object> { region, houseId, itemId };
            var values = new List<string>();
            foreach (var stats in batch)
            {
                var offset = parameters.Count;
                parameters.AddRange([stats.Slot.StartUtc, stats.Slot.EndUtc, WholeCopper(stats.MinimumUnitPrice),
                    WholeCopper(stats.P5UnitPrice), WholeCopper(stats.P25UnitPrice), WholeCopper(stats.MedianUnitPrice),
                    stats.SnapshotCount, (double)stats.AverageListedUnits]);
                var fields = Enumerable.Range(offset, 8).Select(i => "{" + i + "}");
                values.Add("({0},{1},{2}," + string.Join(",", fields) + ")");
            }
            const string insert = """
                INSERT INTO ItemTimeSlotStatCache
                (Region,HouseId,ItemId,StartUtc,EndUtc,MinimumUnitPriceCopper,P5UnitPriceCopper,
                 P25UnitPriceCopper,MedianUnitPriceCopper,SnapshotCount,AvgListedUnits) VALUES
                """;
            var statement = FormattableStringFactory.Create(insert + string.Join(",", values), parameters.ToArray());
            await db.Database.ExecuteSqlAsync(statement, cancellationToken);
        }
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

            var bounds = SevenDayWindow(latest.SnapshotUtc);
            var screener = await ReadOrAddScreenerAsync(db, region, houseId, itemId, bounds, cancellationToken)
                ?? throw new InvalidOperationException($"Missing screener statistics for item {itemId} in {region} house {houseId}.");
            results.Add(new ItemStats(itemId, latest.MinimumUnitPrice, latest.TotalListedUnits, screener));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return results;
    }

    public async Task<IReadOnlyDictionary<int, CategoryItemStats>> GetCategoryItemStatsAsync(string region, int houseId,
        IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stats = new Dictionary<int, CategoryItemStats>();
        if (itemIds.Count == 0)
            return stats;

        var now = clock.GetUtcNow().UtcDateTime;
        var endUtc = now.Date.AddHours(now.Hour + 1);
        var startUtc = endUtc.AddDays(-7);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var houseScans = db.CommoditySnapshots.Where(scan => scan.Region == region && scan.HouseId == houseId);
        var prices = await houseScans
            .Where(scan => (scan.UpstreamSnapshotUtc ?? scan.DownloadedUtc) >= startUtc
                && (scan.UpstreamSnapshotUtc ?? scan.DownloadedUtc) < endUtc)
            .SelectMany(scan => scan.Observations.Where(row =>
                row.Quantity > 0 && row.UnitPriceCopper > 0 && itemIds.Contains(row.ItemId)))
            .GroupBy(row => new { row.ItemId, row.UnitPriceCopper })
            .Select(group => new { group.Key.ItemId, group.Key.UnitPriceCopper, Units = group.Sum(row => (decimal)row.Quantity) })
            .OrderBy(row => row.UnitPriceCopper)
            .ToListAsync(cancellationToken);
        var pooledP5 = prices.GroupBy(row => row.ItemId).ToDictionary(group => group.Key, group =>
            (long)ListedPrice.Percentile(group.Select(row => new ListedPrice(row.UnitPriceCopper, row.Units)).ToArray(),
                group.Sum(row => row.Units) * 0.05m));

        var latestByItem = await GetLatestEligibleTimesAsync(houseScans, itemIds, cancellationToken);
        foreach (var (itemId, latestUtc) in latestByItem)
        {
            var summary = await ReadOrAddScreenerAsync(db, region, houseId, itemId, SevenDayWindow(latestUtc), cancellationToken);
            stats.Add(itemId, new CategoryItemStats(pooledP5.TryGetValue(itemId, out var p5) ? p5 : null,
                summary?.SpreadPercentage));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return stats;
    }

    public async Task<IReadOnlyDictionary<int, CraftingItemStats>> GetCraftingItemStatsAsync(string region, int houseId,
        IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken,
        IReadOnlySet<int>? volumeItemIds = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stats = new Dictionary<int, CraftingItemStats>();
        if (itemIds.Count == 0)
            return stats;

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var houseScans = db.CommoditySnapshots.Where(scan => scan.Region == region && scan.HouseId == houseId);
        var latestByItem = await GetLatestEligibleTimesAsync(houseScans, itemIds, cancellationToken);
        var volumeWindows = new List<(int ItemId, UtcSlot Bounds)>();
        foreach (var (itemId, latestUtc) in latestByItem)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bounds = SevenDayWindow(latestUtc);
            var summary = await ReadOrAddScreenerAsync(db, region, houseId, itemId, bounds, cancellationToken,
                requireMedian: true);
            if (summary?.MedianHourlyP5Copper is not long price)
                continue;

            stats.Add(itemId, new CraftingItemStats(price, summary.LowestHourlyP5Copper,
                summary.HighestHourlyP5Copper, null));
            if (volumeItemIds is null || volumeItemIds.Contains(itemId))
                volumeWindows.Add((itemId, bounds));
        }

        foreach (var window in volumeWindows.GroupBy(item => item.Bounds))
        {
            var scans = InScreenerWindow(houseScans, window.Key);
            var scanCount = await scans.CountAsync(cancellationToken);
            var windowItemIds = window.Select(item => item.ItemId).ToArray();
            var listedUnits = await scans.SelectMany(scan => scan.Observations)
                .Where(o => windowItemIds.Contains(o.ItemId) && o.UnitPriceCopper > 0 && o.Quantity > 0)
                .GroupBy(o => o.ItemId)
                .Select(group => new { ItemId = group.Key, Units = group.Sum(o => (decimal)o.Quantity) })
                .ToDictionaryAsync(row => row.ItemId, row => row.Units, cancellationToken);
            foreach (var itemId in windowItemIds)
                stats[itemId] = stats[itemId] with { AverageListedUnits = listedUnits[itemId] / scanCount };
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return stats;
    }

    private static Task<Dictionary<int, DateTime>> GetLatestEligibleTimesAsync(IQueryable<CommoditySnapshot> houseScans,
        IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken) => houseScans
        .SelectMany(scan => scan.Observations.Where(row =>
                row.Quantity > 0 && row.UnitPriceCopper > 0 && itemIds.Contains(row.ItemId)),
            (scan, row) => new { row.ItemId, Timestamp = scan.UpstreamSnapshotUtc ?? scan.DownloadedUtc })
        .GroupBy(row => row.ItemId)
        .Select(group => new { ItemId = group.Key, Latest = group.Max(row => row.Timestamp) })
        .ToDictionaryAsync(row => row.ItemId, row => DateTime.SpecifyKind(row.Latest, DateTimeKind.Utc), cancellationToken);

    private static UtcSlot SevenDayWindow(DateTime anchorUtc) => ResolveLookback(anchorUtc, TimeSpan.FromDays(7));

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
        int houseId, int itemId, UtcSlot bounds, CancellationToken cancellationToken, bool requireMedian = false)
    {
        var cached = await db.ScreenerSlotStatCache.SingleOrDefaultAsync(row =>
            row.Region == region && row.HouseId == houseId && row.ItemId == itemId
            && row.StartUtc == bounds.StartUtc && row.EndUtc == bounds.EndUtc, cancellationToken);
        if (cached is not null && (!requireMedian || cached.MedianHourlyP5Copper.HasValue))
            return cached;

        var snapshots = InScreenerWindow(EligibleSnapshots(db, region, houseId, itemId), bounds);
        var history = await ReadStatisticsAsync(snapshots, region, houseId, itemId, cancellationToken);
        if (history.Count == 0)
            return null;

        var hourlyP5 = CommodityStatistics.CalculateHourlyP5(history).Order().ToArray();
        var median = WholeCopper((hourlyP5[(hourlyP5.Length - 1) / 2] + hourlyP5[hourlyP5.Length / 2]) / 2);
        if (cached is not null)
        {
            cached.MedianHourlyP5Copper = median;
            return cached;
        }

        var low = hourlyP5[0];
        var high = hourlyP5[^1];
        var row = new ScreenerSlotStatCache
        {
            Region = region,
            HouseId = houseId,
            ItemId = itemId,
            StartUtc = bounds.StartUtc,
            EndUtc = bounds.EndUtc,
            LowestHourlyP5Copper = WholeCopper(low),
            HighestHourlyP5Copper = WholeCopper(high),
            MedianHourlyP5Copper = median,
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

    private static IQueryable<CommoditySnapshot> InScreenerWindow(IQueryable<CommoditySnapshot> snapshots,
        UtcSlot bounds) =>
        snapshots.Where(snapshot => (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) >= bounds.StartUtc
            && (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) <= bounds.EndUtc);

    private static void ValidateBounds(UtcSlot bounds)
    {
        if (bounds.StartUtc.Kind != DateTimeKind.Utc || bounds.EndUtc.Kind != DateTimeKind.Utc
            || bounds.EndUtc < bounds.StartUtc)
            throw new ArgumentException("Expected UTC bounds with the end at or after the start.", nameof(bounds));
    }

    private static long WholeCopper(decimal price) => (long)Math.Round(price, 0, MidpointRounding.ToPositiveInfinity);
}
