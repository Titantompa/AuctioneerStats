using AuctioneerStats.Data.Entities;
using AuctioneerStats.Services.Models;

namespace AuctioneerStats.Services;

public static class AuctionStatisticsCalculator
{
    public static IReadOnlyList<AuctionSnapshotStatistics> CalculateSnapshots(
        IEnumerable<AuctionEntry> listings, int factionId, int itemId) => listings
        .Where(listing => listing.FactionId == factionId && listing.ItemId == itemId &&
                          listing.BuyoutPrice > 0 && listing.Quantity > 0)
        .GroupBy(listing => listing.ImportedFileId)
        .Select(CalculateSnapshot)
        .OrderBy(snapshot => snapshot.LastScannedTimestamp)
        .ThenBy(snapshot => snapshot.ImportedFileId)
        .ToArray();

    public static IReadOnlyList<AuctionSlotStatistics> CalculateSlots(
        IEnumerable<AuctionSnapshotStatistics> snapshots, IEnumerable<UtcStatisticsSlot> slots)
    {
        var orderedSnapshots = snapshots.OrderBy(snapshot => snapshot.LastScannedTimestamp).ToArray();
        var results = new List<AuctionSlotStatistics>();
        foreach (var slot in slots)
        {
            var first = FindFirstSnapshotAtOrAfter(orderedSnapshots, slot.StartUtc);
            var end = FindFirstSnapshotAtOrAfter(orderedSnapshots, slot.EndUtc);
            if (first >= end)
            {
                continue;
            }

            var slotSnapshots = orderedSnapshots[first..end];
            results.Add(new AuctionSlotStatistics(
                slot,
                CalculateMedian(slotSnapshots, snapshot => snapshot.MinUnitPrice),
                CalculateP5Median(slotSnapshots),
                CalculateMedian(slotSnapshots, snapshot => snapshot.P25UnitPrice),
                CalculateMedian(slotSnapshots, snapshot => snapshot.MedianUnitPrice),
                slotSnapshots.Length,
                slotSnapshots.Average(snapshot => (double)snapshot.TotalListedUnits)));
        }

        return results;
    }

    internal static decimal CalculateP5Median(IEnumerable<AuctionSnapshotStatistics> snapshots) =>
        CalculateMedian(snapshots, snapshot => snapshot.P5UnitPrice);

    internal static IReadOnlyList<LiquidityDepthLevel> CalculateLiquidityDepth(
        IEnumerable<(long BuyoutPrice, int Quantity)> eligibleStacks, int maxLevels)
    {
        var prices = eligibleStacks.GroupBy(stack => (decimal)stack.BuyoutPrice / stack.Quantity)
            .Select(group => (UnitPrice: group.Key, AuctionCount: group.Count(),
                Units: group.Sum(stack => (long)stack.Quantity), Cost: group.Sum(stack => (decimal)stack.BuyoutPrice)))
            .OrderBy(level => level.UnitPrice).ToArray();
        if (prices.Length == 0)
        {
            return [];
        }

        var totalUnits = prices.Sum(level => level.Units);
        var lower = prices[0].UnitPrice;
        var upper = prices[^1].UnitPrice;
        if (prices.Length > maxLevels)
        {
            var quantities = prices.Select(level => (level.UnitPrice, level.Units));
            var p5 = FindPriceAtRank(quantities, (long)decimal.Ceiling(totalUnits * 0.05m));
            var p95 = FindPriceAtRank(quantities, (long)decimal.Ceiling(totalUnits * 0.95m));
            // These sentinel bounds also cover a missing price strictly inside either percentile.
            var innerLower = prices.FirstOrDefault(level => level.UnitPrice > p5, prices[^1]).UnitPrice;
            var innerUpper = prices.LastOrDefault(level => level.UnitPrice < p95, prices[0]).UnitPrice;
            if (innerLower < innerUpper)
            {
                lower = innerLower;
                upper = innerUpper;
            }
        }

        var brackets = prices.GroupBy(level => prices.Length <= maxLevels
            ? level.UnitPrice
            : Math.Min(maxLevels - 1, decimal.Floor((Math.Clamp(level.UnitPrice, lower, upper) - lower)
                * maxLevels / (upper - lower))));
        var results = new List<LiquidityDepthLevel>();
        long cumulativeUnits = 0;
        decimal cumulativeCost = 0;
        foreach (var bracket in brackets)
        {
            var units = bracket.Sum(level => level.Units);
            cumulativeUnits += units;
            cumulativeCost += bracket.Sum(level => level.Cost);
            results.Add(new LiquidityDepthLevel(bracket.Last().UnitPrice, bracket.First().UnitPrice,
                bracket.Sum(level => level.AuctionCount), units, cumulativeUnits, cumulativeCost,
                cumulativeUnits * 100m / totalUnits));
        }

        return results;
    }

    private static AuctionSnapshotStatistics CalculateSnapshot(IGrouping<int, AuctionEntry> fileListings)
    {
        var stacks = fileListings
            .Select(listing => (UnitPrice: (decimal)listing.BuyoutPrice / listing.Quantity, Quantity: (long)listing.Quantity))
            .OrderBy(stack => stack.UnitPrice)
            .ToArray();
        var totalUnits = stacks.Sum(stack => stack.Quantity);
        var minUnitPrice = stacks[0].UnitPrice;

        return new AuctionSnapshotStatistics(
            fileListings.Key,
            fileListings.First().LastScannedTimestamp,
            minUnitPrice,
            totalUnits < 10 ? minUnitPrice : FindPriceAtRank(stacks, (long)decimal.Ceiling(totalUnits * 0.05m)),
            FindPriceAtRank(stacks, (long)decimal.Ceiling(totalUnits * 0.25m)),
            FindPriceAtRank(stacks, (long)decimal.Ceiling(totalUnits * 0.50m)),
            totalUnits);
    }

    private static decimal FindPriceAtRank(IEnumerable<(decimal UnitPrice, long Quantity)> stacks, long rank)
    {
        long cumulativeUnits = 0;
        foreach (var stack in stacks)
        {
            cumulativeUnits += stack.Quantity;
            if (cumulativeUnits >= rank)
            {
                return stack.UnitPrice;
            }
        }

        throw new InvalidOperationException($"Rank {rank} exceeds the snapshot's {cumulativeUnits} listed units.");
    }

    private static int FindFirstSnapshotAtOrAfter(AuctionSnapshotStatistics[] snapshots, DateTime utcTime)
    {
        var first = 0;
        var end = snapshots.Length;
        while (first < end)
        {
            var middle = first + (end - first) / 2;
            if (snapshots[middle].LastScannedTimestamp < utcTime)
            {
                first = middle + 1;
            }
            else
            {
                end = middle;
            }
        }

        return first;
    }

    private static decimal CalculateMedian(IEnumerable<AuctionSnapshotStatistics> snapshots,
        Func<AuctionSnapshotStatistics, decimal> selectPrice)
    {
        var sorted = snapshots.OrderBy(selectPrice)
            .ThenBy(snapshot => snapshot.LastScannedTimestamp)
            .ThenBy(snapshot => snapshot.ImportedFileId)
            .ToArray();
        var middle = sorted.Length / 2;
        var upper = sorted[middle];
        if (sorted.Length % 2 == 1)
        {
            return selectPrice(upper);
        }

        var lower = sorted[middle - 1];
        return (selectPrice(lower) * lower.TotalListedUnits + selectPrice(upper) * upper.TotalListedUnits) /
               ((decimal)lower.TotalListedUnits + upper.TotalListedUnits);
    }
}
