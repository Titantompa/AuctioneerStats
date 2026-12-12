using Core.Data.Entities;

namespace Core.Statistics;

public readonly record struct UtcSlot(DateTime StartUtc, DateTime EndUtc);

public sealed record LiquidityLevel(long LowestUnitPrice, long UnitPrice, decimal UnitsAtLevel,
    decimal CumulativeUnits, decimal CumulativeCostCopper, decimal PercentOfTotalSupply);

public sealed record CommoditySnapshotStatistics(
    long SnapshotId,
    DateTime SnapshotUtc,
    decimal MinimumUnitPrice,
    decimal P5UnitPrice,
    decimal P25UnitPrice,
    decimal MedianUnitPrice,
    decimal TotalListedUnits);

public sealed record CommoditySlotStatistics(
    UtcSlot Slot,
    decimal MinimumUnitPrice,
    decimal P5UnitPrice,
    decimal P25UnitPrice,
    decimal MedianUnitPrice,
    int SnapshotCount,
    decimal AverageListedUnits);

public static class CommodityStatistics
{
    public static IReadOnlyList<CommoditySnapshotStatistics> CalculateSnapshots(
        IEnumerable<CommoditySnapshot> snapshots,
        IEnumerable<CommodityObservation> observations,
        string region,
        int houseId,
        int itemId)
    {
        var eligibleBySnapshot = observations
            .Where(observation => observation.ItemId == itemId
                && observation.UnitPriceCopper > 0 && observation.Quantity > 0)
            .ToLookup(observation => observation.SnapshotId);

        var results = new List<CommoditySnapshotStatistics>();
        foreach (var snapshot in snapshots.Where(snapshot => snapshot.Region == region && snapshot.HouseId == houseId))
        {
            var priceLevels = eligibleBySnapshot[snapshot.Id]
                .OrderBy(observation => observation.UnitPriceCopper)
                .ToArray();
            if (priceLevels.Length == 0)
                continue;

            var totalUnits = priceLevels.Sum(observation => (decimal)observation.Quantity);
            var minimum = priceLevels[0].UnitPriceCopper;
            results.Add(new CommoditySnapshotStatistics(
                snapshot.Id,
                snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc,
                minimum,
                totalUnits < 10 ? minimum : PriceAtRank(priceLevels, decimal.Ceiling(totalUnits * 0.05m)),
                PriceAtRank(priceLevels, decimal.Ceiling(totalUnits * 0.25m)),
                PriceAtRank(priceLevels, decimal.Ceiling(totalUnits * 0.50m)),
                totalUnits));
        }

        return results;
    }

    // The observation key guarantees one row per price for a single snapshot and item.
    public static IReadOnlyList<LiquidityLevel> CalculateLiquidityDepth(
        IEnumerable<CommodityObservation> observations, int maxLevels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLevels);
        var prices = observations.Where(o => o.UnitPriceCopper > 0 && o.Quantity > 0)
            .OrderBy(o => o.UnitPriceCopper).ToArray();
        if (prices.Length == 0)
            return [];

        var total = prices.Sum(o => (decimal)o.Quantity);
        var compact = prices.Length > maxLevels;
        var (lower, upper) = compact ? BracketBounds(prices, total) : (0L, 0L);
        long LevelKey(CommodityObservation observation)
        {
            var price = observation.UnitPriceCopper;
            if (!compact)
                return price;
            if (price >= upper)
                return maxLevels - 1;
            // Scale before dividing so exact boundaries start the higher bracket.
            var offset = Math.Max(price - lower, 0);
            return (long)((decimal)offset * maxLevels / (upper - lower));
        }

        decimal units = 0, cost = 0;
        var levels = new List<LiquidityLevel>();
        foreach (var group in prices.GroupBy(LevelKey))
        {
            var quantity = group.Sum(o => (decimal)o.Quantity);
            units += quantity;
            cost += group.Sum(o => (decimal)o.UnitPriceCopper * o.Quantity);
            levels.Add(new LiquidityLevel(group.First().UnitPriceCopper, group.Last().UnitPriceCopper,
                quantity, units, cost, units * 100 / total));
        }
        return levels;
    }

    private static (long Lower, long Upper) BracketBounds(CommodityObservation[] prices, decimal total)
    {
        var p5 = PriceAtRank(prices, decimal.Ceiling(total * 0.05m));
        var p95 = PriceAtRank(prices, decimal.Ceiling(total * 0.95m));
        var lower = prices.FirstOrDefault(o => o.UnitPriceCopper > p5)?.UnitPriceCopper;
        var upper = prices.LastOrDefault(o => o.UnitPriceCopper < p95)?.UnitPriceCopper;
        return lower < upper
            ? (lower.Value, upper.Value)
            : (prices[0].UnitPriceCopper, prices[^1].UnitPriceCopper);
    }

    public static IReadOnlyList<CommoditySlotStatistics> CalculateSlots(
        IReadOnlyList<CommoditySnapshotStatistics> snapshots,
        IEnumerable<UtcSlot> slots)
    {
        var results = new List<CommoditySlotStatistics>();
        foreach (var slot in slots)
        {
            var members = snapshots
                .Where(snapshot => snapshot.SnapshotUtc >= slot.StartUtc && snapshot.SnapshotUtc < slot.EndUtc)
                .ToArray();
            if (members.Length == 0)
                continue;

            results.Add(new CommoditySlotStatistics(
                slot,
                Median(members, snapshot => snapshot.MinimumUnitPrice),
                Median(members, snapshot => snapshot.P5UnitPrice),
                Median(members, snapshot => snapshot.P25UnitPrice),
                Median(members, snapshot => snapshot.MedianUnitPrice),
                members.Length,
                members.Average(snapshot => snapshot.TotalListedUnits)));
        }

        return results;
    }

    public static IEnumerable<decimal> CalculateHourlyP5(IEnumerable<CommoditySnapshotStatistics> snapshots) =>
        snapshots.GroupBy(snapshot => snapshot.SnapshotUtc.Ticks / TimeSpan.TicksPerHour)
            .Select(hour => Median(hour.ToArray(), snapshot => snapshot.P5UnitPrice));

    private static long PriceAtRank(CommodityObservation[] priceLevels, decimal rank)
    {
        decimal cumulativeUnits = 0;
        foreach (var level in priceLevels)
        {
            cumulativeUnits += level.Quantity;
            if (cumulativeUnits >= rank)
                return level.UnitPriceCopper;
        }

        throw new InvalidOperationException($"Rank {rank} exceeds the snapshot's {cumulativeUnits} listed units.");
    }

    private static decimal Median(
        CommoditySnapshotStatistics[] snapshots,
        Func<CommoditySnapshotStatistics, decimal> selectPrice)
    {
        var ordered = snapshots.OrderBy(selectPrice)
            .ThenBy(snapshot => snapshot.SnapshotUtc)
            .ThenBy(snapshot => snapshot.SnapshotId)
            .ToArray();

        var middle = ordered.Length / 2;
        var upper = ordered[middle];
        var upperPrice = selectPrice(upper);
        if (ordered.Length % 2 == 1)
            return upperPrice;

        var lower = ordered[middle - 1];
        var lowerPrice = selectPrice(lower);
        var totalUnits = lower.TotalListedUnits + upper.TotalListedUnits;

        // Express the weighted mean as an offset when the weighted sum could overflow.
        if (totalUnits > decimal.MaxValue / upperPrice)
            return lowerPrice + (upperPrice - lowerPrice) * (upper.TotalListedUnits / totalUnits);

        return (lowerPrice * lower.TotalListedUnits + upperPrice * upper.TotalListedUnits) / totalUnits;
    }
}
