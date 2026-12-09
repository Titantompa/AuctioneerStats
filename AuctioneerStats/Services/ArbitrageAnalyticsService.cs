using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using AuctioneerStats.Services.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AuctioneerStats.Services;

public interface IArbitrageAnalyticsService
{
    Task<AuctionItemStatistics?> GetItemStatsAsync(int factionId, int itemId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuctionItemStatistics>> GetItemStatsAsync(int factionId, IReadOnlyList<int> itemIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LiquidityDepthLevel>> GetLiquidityDepthAsync(int factionId, int itemId,
        CancellationToken cancellationToken = default);

    Task<ItemSnapshotHistory?> GetItemSnapshotHistoryAsync(int factionId, int itemId, DateTime nowUtc,
        CancellationToken cancellationToken = default);

    Task<AuctionSlotStatistics?> GetSlotStatisticsAsync(int factionId, int itemId, UtcStatisticsSlot slot,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<UtcStatisticsSlot, AuctionSlotStatistics>> GetSlotStatisticsAsync(int factionId,
        int itemId, IReadOnlyList<UtcStatisticsSlot> slots, CancellationToken cancellationToken = default);

    Task<ScreenerSummary?> GetScreenerSummaryAsync(int factionId, int itemId, UtcStatisticsSlot lookback,
        CancellationToken cancellationToken = default);

    /// <param name="duration">The UTC lookback duration. Zero includes all eligible snapshots.</param>
    Task<ScreenerSummary?> GetScreenerSummaryAsync(int factionId, int itemId, TimeSpan duration,
        CancellationToken cancellationToken = default);
}

public sealed class ArbitrageAnalyticsService(
    IDbContextFactory<AppDbContext> contextFactory,
    IOptions<LiquidityDepthOptions> liquidityDepthOptions) : IArbitrageAnalyticsService
{
    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);
    private static readonly TimeSpan SevenDays = TimeSpan.FromDays(7);
    private static readonly TimeSpan ThirtyDays = TimeSpan.FromDays(30);

    public async Task<AuctionItemStatistics?> GetItemStatsAsync(int factionId, int itemId,
        CancellationToken cancellationToken = default) =>
        (await GetItemStatsAsync(factionId, [itemId], cancellationToken)).SingleOrDefault();

    public async Task<IReadOnlyList<AuctionItemStatistics>> GetItemStatsAsync(int factionId, IReadOnlyList<int> itemIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        cancellationToken.ThrowIfCancellationRequested();
        if (itemIds.Count == 0)
        {
            return [];
        }

        var requestedIds = itemIds.Distinct().ToArray();
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        // Keep current snapshots and summaries consistent with each other and with import invalidation.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var factionListings = EligibleListings(context, factionId);
        // A catalog-wide filter can exceed SQLite's variable limit if EF sends one parameter per item.
        var requestedListings = factionListings.Where(entry => EF.Parameter(requestedIds).Contains(entry.ItemId));
        var latestTimes = requestedListings.GroupBy(entry => entry.ItemId).Select(group => new
        {
            ItemId = group.Key,
            LastScannedTimestamp = group.Max(entry => entry.LastScannedTimestamp)
        });
        var latestListings = await (from entry in requestedListings
            join latest in latestTimes on new { entry.ItemId, entry.LastScannedTimestamp } equals latest
            select entry).ToArrayAsync(cancellationToken);

        var latestSnapshots = latestListings.GroupBy(entry => entry.ItemId)
            .Select(item => (ItemId: item.Key,
                Snapshot: AuctionStatisticsCalculator.CalculateSnapshots(item, factionId, item.Key)[^1]));
        var results = new Dictionary<int, AuctionItemStatistics>();
        foreach (var items in latestSnapshots.GroupBy(item => ResolveDatedLookback(item.Snapshot.LastScannedTimestamp, SevenDays)))
        {
            var ids = items.Select(item => item.ItemId).ToArray();
            var summaries = await LoadScreenerSummariesAsync(context, factionListings, factionId, ids, items.Key, cancellationToken);
            foreach (var (itemId, snapshot) in items)
            {
                results.Add(itemId, new AuctionItemStatistics(itemId, snapshot.MinUnitPrice, snapshot.TotalListedUnits,
                    ToScreenerSummary(summaries[itemId])));
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return requestedIds.Where(results.ContainsKey).Select(itemId => results[itemId]).ToArray();
    }

    public async Task<IReadOnlyList<LiquidityDepthLevel>> GetLiquidityDepthAsync(int factionId, int itemId,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var listings = EligibleListings(context, factionId, itemId);
        var latestImport = listings.OrderByDescending(entry => entry.LastScannedTimestamp)
            .ThenByDescending(entry => entry.ImportedFileId)
            .Select(entry => entry.ImportedFileId).Take(1);
        var stacks = await listings.Where(entry => latestImport.Contains(entry.ImportedFileId))
            .Select(entry => new { entry.BuyoutPrice, entry.Quantity }).ToArrayAsync(cancellationToken);

        return AuctionStatisticsCalculator.CalculateLiquidityDepth(stacks.Select(stack => (stack.BuyoutPrice, stack.Quantity)),
            liquidityDepthOptions.Value.MaxLevels);
    }

    public async Task<ItemSnapshotHistory?> GetItemSnapshotHistoryAsync(int factionId, int itemId, DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var cutoff = nowUtc.AddDays(-3);
        var bounds = await EligibleListings(context, factionId, itemId).GroupBy(entry => entry.ItemId)
            .Select(entries => new
            {
                Earliest = entries.Min(entry => entry.LastScannedTimestamp),
                Latest = entries.Max(entry => entry.LastScannedTimestamp),
                Recent = entries.Max(entry => entry.LastScannedTimestamp >= cutoff &&
                    entry.LastScannedTimestamp <= nowUtc ? 1 : 0)
            }).SingleOrDefaultAsync(cancellationToken);
        return bounds is null ? null : new ItemSnapshotHistory(bounds.Earliest, bounds.Latest, bounds.Recent == 1);
    }

    public async Task<AuctionSlotStatistics?> GetSlotStatisticsAsync(int factionId, int itemId, UtcStatisticsSlot slot,
        CancellationToken cancellationToken = default) =>
        (await GetSlotStatisticsAsync(factionId, itemId, [slot], cancellationToken)).GetValueOrDefault(slot);

    public async Task<IReadOnlyDictionary<UtcStatisticsSlot, AuctionSlotStatistics>> GetSlotStatisticsAsync(
        int factionId, int itemId, IReadOnlyList<UtcStatisticsSlot> slots, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var slot in slots)
        {
            ValidateBounds(slot, nameof(slots));
        }

        var requested = slots.Where(slot => slot.StartUtc < slot.EndUtc).ToHashSet();
        if (requested.Count == 0)
        {
            return new Dictionary<UtcStatisticsSlot, AuctionSlotStatistics>();
        }

        var startUtc = requested.Min(slot => slot.StartUtc);
        var endUtc = requested.Max(slot => slot.EndUtc);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var cache = context.ItemTimeSlotStatCaches.AsNoTracking().Where(row => row.FactionId == factionId &&
            row.ItemId == itemId && row.StartUtc >= startUtc && row.StartUtc < endUtc && row.EndUtc <= endUtc);

        async Task<Dictionary<UtcStatisticsSlot, AuctionSlotStatistics>> ReadCacheAsync() =>
            (await cache.ToArrayAsync(cancellationToken)).Select(ToSlotStatistics)
                .Where(summary => requested.Contains(summary.Slot)).ToDictionary(summary => summary.Slot);

        var results = await ReadCacheAsync();
        if (results.Count == requested.Count)
        {
            return results;
        }

        // SQLite takes its write lock here. Recheck the cache and read observations under the same lock as imports.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        results = await ReadCacheAsync();
        var missing = requested.Where(slot => !results.ContainsKey(slot)).ToArray();
        if (missing.Length == 0)
        {
            return results;
        }

        var firstMissing = missing.Min(slot => slot.StartUtc);
        var lastMissing = missing.Max(slot => slot.EndUtc);
        var listings = EligibleListings(context, factionId, itemId);
        var timestamps = await listings.Where(entry => entry.LastScannedTimestamp >= firstMissing &&
                entry.LastScannedTimestamp < lastMissing)
            .Select(entry => entry.LastScannedTimestamp).Distinct().OrderBy(timestamp => timestamp)
            .ToArrayAsync(cancellationToken);
        var occupied = missing.Where(slot =>
        {
            var index = Array.BinarySearch(timestamps, slot.StartUtc);
            index = index < 0 ? ~index : index;
            return index < timestamps.Length && timestamps[index] < slot.EndUtc;
        }).ToArray();
        if (occupied.Length == 0)
        {
            return results;
        }

        var firstOccupied = occupied.Min(slot => slot.StartUtc);
        var lastOccupied = occupied.Max(slot => slot.EndUtc);
        var observations = await listings
            .Where(entry => entry.LastScannedTimestamp >= firstOccupied && entry.LastScannedTimestamp < lastOccupied)
            .ToArrayAsync(cancellationToken);
        var snapshots = AuctionStatisticsCalculator.CalculateSnapshots(observations, factionId, itemId);
        foreach (var statistics in AuctionStatisticsCalculator.CalculateSlots(snapshots, occupied))
        {
            var cached = new ItemTimeSlotStatCache
            {
                FactionId = factionId,
                ItemId = itemId,
                StartUtc = statistics.Slot.StartUtc,
                EndUtc = statistics.Slot.EndUtc,
                MinUnitPrice = ToWholeCopper(statistics.MinUnitPrice),
                P5UnitPrice = ToWholeCopper(statistics.P5UnitPrice),
                P25UnitPrice = ToWholeCopper(statistics.P25UnitPrice),
                MedianUnitPrice = ToWholeCopper(statistics.MedianUnitPrice),
                SnapshotCount = statistics.SnapshotCount,
                AvgListedUnits = statistics.AvgListedUnits
            };
            context.ItemTimeSlotStatCaches.Add(cached);
            results.Add(statistics.Slot, ToSlotStatistics(cached));
        }
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return results;
    }

    public Task<ScreenerSummary?> GetScreenerSummaryAsync(int factionId, int itemId, UtcStatisticsSlot lookback,
        CancellationToken cancellationToken = default)
    {
        ValidateBounds(lookback, nameof(lookback));
        return GetScreenerSummaryAsync(factionId, itemId, lookback, TimeSpan.Zero, cancellationToken);
    }

    public Task<ScreenerSummary?> GetScreenerSummaryAsync(int factionId, int itemId, TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        return GetScreenerSummaryAsync(factionId, itemId, null, duration, cancellationToken);
    }

    private async Task<ScreenerSummary?> GetScreenerSummaryAsync(int factionId, int itemId,
        UtcStatisticsSlot? suppliedBounds, TimeSpan duration, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (suppliedBounds is { } fixedBounds &&
            await FindScreenerSummaryAsync(context, factionId, itemId, fixedBounds, cancellationToken) is { } hit)
        {
            return ToScreenerSummary(hit);
        }

        // Read the anchor, the cache, and any observations in the same transaction as the cache write.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var listings = EligibleListings(context, factionId, itemId);
        var bounds = suppliedBounds ?? await ResolveLookbackAsync(listings, duration, cancellationToken);
        if (bounds is not { } lookback)
        {
            return null;
        }

        var cached = await FindScreenerSummaryAsync(context, factionId, itemId, lookback, cancellationToken);
        if (cached is not null)
        {
            return ToScreenerSummary(cached);
        }

        var observations = await ListingsInLookback(listings, lookback).ToArrayAsync(cancellationToken);
        var snapshots = AuctionStatisticsCalculator.CalculateSnapshots(observations, factionId, itemId);
        if (snapshots.Count == 0)
        {
            return null;
        }

        cached = CalculateScreenerCacheEntry(snapshots, factionId, itemId, lookback);
        context.ScreenerSlotStatCaches.Add(cached);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToScreenerSummary(cached);
    }

    private static async Task<Dictionary<int, ScreenerSlotStatCache>> LoadScreenerSummariesAsync(AppDbContext context,
        IQueryable<AuctionEntry> listings, int factionId, int[] itemIds, UtcStatisticsSlot lookback,
        CancellationToken cancellationToken)
    {
        var summaries = await ScreenerCacheRows(context, factionId, lookback)
            .Where(row => EF.Parameter(itemIds).Contains(row.ItemId)).ToDictionaryAsync(row => row.ItemId, cancellationToken);
        var missingIds = itemIds.Where(itemId => !summaries.ContainsKey(itemId)).ToArray();
        if (missingIds.Length == 0)
        {
            return summaries;
        }

        var observations = await ListingsInLookback(listings, lookback)
            .Where(entry => EF.Parameter(missingIds).Contains(entry.ItemId)).ToArrayAsync(cancellationToken);
        foreach (var item in observations.GroupBy(entry => entry.ItemId))
        {
            var snapshots = AuctionStatisticsCalculator.CalculateSnapshots(item, factionId, item.Key);
            var summary = CalculateScreenerCacheEntry(snapshots, factionId, item.Key, lookback);
            summaries.Add(item.Key, summary);
            context.ScreenerSlotStatCaches.Add(summary);
        }

        return summaries;
    }

    private static ScreenerSlotStatCache CalculateScreenerCacheEntry(IEnumerable<AuctionSnapshotStatistics> snapshots,
        int factionId, int itemId, UtcStatisticsSlot lookback)
    {
        var hourlyPrices = snapshots.GroupBy(snapshot => StartOfUtcHour(snapshot.LastScannedTimestamp))
            .Select(AuctionStatisticsCalculator.CalculateP5Median).ToArray();
        var low = hourlyPrices.Min();
        var high = hourlyPrices.Max();
        return new ScreenerSlotStatCache
        {
            FactionId = factionId,
            ItemId = itemId,
            StartUtc = lookback.StartUtc,
            EndUtc = lookback.EndUtc,
            LowestHourlyP5UnitPrice = ToWholeCopper(low),
            HighestHourlyP5UnitPrice = ToWholeCopper(high),
            SpreadPercentage = low == 0 ? null : (high - low) / low * 100m
        };
    }

    private static IQueryable<AuctionEntry> EligibleListings(AppDbContext context, int factionId) =>
        context.AuctionEntries.AsNoTracking().Where(entry => entry.FactionId == factionId &&
            entry.BuyoutPrice > 0 && entry.Quantity > 0);

    private static IQueryable<AuctionEntry> EligibleListings(AppDbContext context, int factionId, int itemId) =>
        EligibleListings(context, factionId).Where(entry => entry.ItemId == itemId);

    private static IQueryable<AuctionEntry> ListingsInLookback(IQueryable<AuctionEntry> listings, UtcStatisticsSlot lookback) =>
        listings.Where(entry => entry.LastScannedTimestamp >= lookback.StartUtc && entry.LastScannedTimestamp <= lookback.EndUtc);

    private static async Task<UtcStatisticsSlot?> ResolveLookbackAsync(IQueryable<AuctionEntry> listings,
        TimeSpan duration, CancellationToken cancellationToken)
    {
        var latest = await listings.OrderByDescending(entry => entry.LastScannedTimestamp)
            .Select(entry => (DateTime?)entry.LastScannedTimestamp).FirstOrDefaultAsync(cancellationToken);
        if (latest is not { } anchor)
        {
            return null;
        }

        if (duration == TimeSpan.Zero)
        {
            var earliest = await listings.OrderBy(entry => entry.LastScannedTimestamp)
                .Select(entry => entry.LastScannedTimestamp).FirstAsync(cancellationToken);
            return new UtcStatisticsSlot(earliest, anchor);
        }

        return ResolveDatedLookback(anchor, duration);
    }

    private static UtcStatisticsSlot ResolveDatedLookback(DateTime anchor, TimeSpan duration)
    {
        var end = anchor;
        if (duration == SevenDays || duration == ThirtyDays)
        {
            end = anchor.Date.AddDays(1);
        }
        else if (duration == OneDay)
        {
            end = StartOfUtcHour(anchor).AddHours(1);
        }

        return new UtcStatisticsSlot(end - duration, end);
    }

    private static Task<ScreenerSlotStatCache?> FindScreenerSummaryAsync(AppDbContext context, int factionId, int itemId,
        UtcStatisticsSlot lookback, CancellationToken cancellationToken) =>
        ScreenerCacheRows(context, factionId, lookback).SingleOrDefaultAsync(row => row.ItemId == itemId, cancellationToken);

    private static IQueryable<ScreenerSlotStatCache> ScreenerCacheRows(AppDbContext context, int factionId,
        UtcStatisticsSlot lookback) => context.ScreenerSlotStatCaches.AsNoTracking().Where(row =>
            row.FactionId == factionId && row.StartUtc == lookback.StartUtc && row.EndUtc == lookback.EndUtc);

    private static void ValidateBounds(UtcStatisticsSlot bounds, string parameterName)
    {
        if (bounds.StartUtc.Kind != DateTimeKind.Utc || bounds.EndUtc.Kind != DateTimeKind.Utc ||
            bounds.StartUtc > bounds.EndUtc)
        {
            throw new ArgumentException("Bounds must be UTC and the start must be at or before the end.", parameterName);
        }
    }

    private static DateTime StartOfUtcHour(DateTime timestamp) =>
        new(timestamp.Ticks - timestamp.Ticks % TimeSpan.TicksPerHour, DateTimeKind.Utc);

    private static long ToWholeCopper(decimal price) => decimal.ToInt64(decimal.Ceiling(price));

    private static AuctionSlotStatistics ToSlotStatistics(ItemTimeSlotStatCache cache) =>
        new(new UtcStatisticsSlot(cache.StartUtc, cache.EndUtc), cache.MinUnitPrice, cache.P5UnitPrice,
            cache.P25UnitPrice, cache.MedianUnitPrice, cache.SnapshotCount, cache.AvgListedUnits);

    private static ScreenerSummary ToScreenerSummary(ScreenerSlotStatCache cache) =>
        new(new UtcStatisticsSlot(cache.StartUtc, cache.EndUtc), cache.LowestHourlyP5UnitPrice,
            cache.HighestHourlyP5UnitPrice, cache.SpreadPercentage);
}
