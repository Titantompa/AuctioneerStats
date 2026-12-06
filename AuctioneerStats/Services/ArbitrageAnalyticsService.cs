using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using AuctioneerStats.Services.Models;
using Microsoft.EntityFrameworkCore;

namespace AuctioneerStats.Services;

public interface IArbitrageAnalyticsService
{
    Task<AuctionSlotStatistics?> GetSlotStatisticsAsync(int factionId, int itemId, UtcStatisticsSlot slot,
        CancellationToken cancellationToken = default);

    Task<ScreenerSummary?> GetScreenerSummaryAsync(int factionId, int itemId, UtcStatisticsSlot lookback,
        CancellationToken cancellationToken = default);

    /// <param name="duration">The UTC lookback duration. Zero includes all eligible snapshots.</param>
    Task<ScreenerSummary?> GetScreenerSummaryAsync(int factionId, int itemId, TimeSpan duration,
        CancellationToken cancellationToken = default);
}

public sealed class ArbitrageAnalyticsService(IDbContextFactory<AppDbContext> contextFactory) : IArbitrageAnalyticsService
{
    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);
    private static readonly TimeSpan SevenDays = TimeSpan.FromDays(7);
    private static readonly TimeSpan ThirtyDays = TimeSpan.FromDays(30);

    public async Task<AuctionSlotStatistics?> GetSlotStatisticsAsync(int factionId, int itemId, UtcStatisticsSlot slot,
        CancellationToken cancellationToken = default)
    {
        ValidateBounds(slot, nameof(slot));
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var cache = context.ItemTimeSlotStatCaches.AsNoTracking().Where(row => row.FactionId == factionId &&
            row.ItemId == itemId && row.StartUtc == slot.StartUtc && row.EndUtc == slot.EndUtc);
        var cached = await cache.SingleOrDefaultAsync(cancellationToken);
        if (cached is not null)
        {
            return ToSlotStatistics(cached);
        }

        // SQLite takes its write lock here. Recheck the cache and read observations under the same lock as imports.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        cached = await cache.SingleOrDefaultAsync(cancellationToken);
        if (cached is not null)
        {
            return ToSlotStatistics(cached);
        }

        var listings = await EligibleListings(context, factionId, itemId)
            .Where(entry => entry.LastScannedTimestamp >= slot.StartUtc && entry.LastScannedTimestamp < slot.EndUtc)
            .ToArrayAsync(cancellationToken);
        var snapshots = AuctionStatisticsCalculator.CalculateSnapshots(listings, factionId, itemId);
        var statistics = AuctionStatisticsCalculator.CalculateSlots(snapshots, [slot]).SingleOrDefault();
        if (statistics is null)
        {
            return null;
        }

        cached = new ItemTimeSlotStatCache
        {
            FactionId = factionId,
            ItemId = itemId,
            StartUtc = slot.StartUtc,
            EndUtc = slot.EndUtc,
            MinUnitPrice = ToWholeCopper(statistics.MinUnitPrice),
            P5UnitPrice = ToWholeCopper(statistics.P5UnitPrice),
            P25UnitPrice = ToWholeCopper(statistics.P25UnitPrice),
            MedianUnitPrice = ToWholeCopper(statistics.MedianUnitPrice),
            SnapshotCount = statistics.SnapshotCount,
            AvgListedUnits = statistics.AvgListedUnits
        };
        context.ItemTimeSlotStatCaches.Add(cached);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToSlotStatistics(cached);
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

        var observations = await listings.Where(entry => entry.LastScannedTimestamp >= lookback.StartUtc &&
                entry.LastScannedTimestamp <= lookback.EndUtc).ToArrayAsync(cancellationToken);
        var snapshots = AuctionStatisticsCalculator.CalculateSnapshots(observations, factionId, itemId);
        if (snapshots.Count == 0)
        {
            return null;
        }

        var hourlyPrices = snapshots.GroupBy(snapshot => StartOfUtcHour(snapshot.LastScannedTimestamp))
            .Select(AuctionStatisticsCalculator.CalculateP5Median).ToArray();
        var low = hourlyPrices.Min();
        var high = hourlyPrices.Max();
        cached = new ScreenerSlotStatCache
        {
            FactionId = factionId,
            ItemId = itemId,
            StartUtc = lookback.StartUtc,
            EndUtc = lookback.EndUtc,
            LowestHourlyP5UnitPrice = ToWholeCopper(low),
            HighestHourlyP5UnitPrice = ToWholeCopper(high),
            SpreadPercentage = low == 0 ? null : (high - low) / low * 100m
        };
        context.ScreenerSlotStatCaches.Add(cached);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToScreenerSummary(cached);
    }

    private static IQueryable<AuctionEntry> EligibleListings(AppDbContext context, int factionId, int itemId) =>
        context.AuctionEntries.AsNoTracking().Where(entry => entry.FactionId == factionId && entry.ItemId == itemId &&
            entry.BuyoutPrice > 0 && entry.Quantity > 0);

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
        context.ScreenerSlotStatCaches.AsNoTracking().SingleOrDefaultAsync(row => row.FactionId == factionId &&
            row.ItemId == itemId && row.StartUtc == lookback.StartUtc && row.EndUtc == lookback.EndUtc, cancellationToken);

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
