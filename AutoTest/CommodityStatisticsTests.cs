using Core.Data.Entities;
using Core.Statistics;

namespace AutoTest;

public sealed class CommodityStatisticsTests
{
    private const int ItemId = 100;
    private const int HouseId = 15;
    private const string Region = "eu";

    [Fact]
    public void PercentilesWeightAggregatedPricesByQuantity()
    {
        var result = Assert.Single(CalculateSnapshots(
            [Snapshot(1)],
            [Observation(1, 10, 1), Observation(1, 20, 99)]));

        Assert.Equal(10m, result.MinimumUnitPrice);
        Assert.Equal(20m, result.P5UnitPrice);
        Assert.Equal(100m, result.TotalListedUnits);
    }

    [Fact]
    public void PercentileRanksIncludeTheLastUnitAtAPriceLevel()
    {
        var result = Assert.Single(CalculateSnapshots(
            [Snapshot(1)],
            [
                Observation(1, 40, 50), Observation(1, 10, 5),
                Observation(1, 30, 25), Observation(1, 20, 20)
            ]));

        Assert.Equal(10m, result.P5UnitPrice);
        Assert.Equal(20m, result.P25UnitPrice);
        Assert.Equal(30m, result.MedianUnitPrice);
    }

    [Fact]
    public void LowStockUsesMinimumForP5AndExcludesInvalidObservations()
    {
        var result = Assert.Single(CalculateSnapshots(
            [Snapshot(1), Snapshot(2), Snapshot(3)],
            [
                Observation(1, 10, 1), Observation(1, 20, 8), Observation(1, 0, 100),
                Observation(1, -1, 100), Observation(1, 1, 0), Observation(1, 2, -3),
                Observation(2, 0, 12)
            ]));

        Assert.Equal(1L, result.SnapshotId);
        Assert.Equal(10m, result.MinimumUnitPrice);
        Assert.Equal(10m, result.P5UnitPrice);
        Assert.Equal(20m, result.P25UnitPrice);
        Assert.Equal(20m, result.MedianUnitPrice);
        Assert.Equal(9m, result.TotalListedUnits);
    }

    [Fact]
    public void EqualSupplyPreservesFractionalCopperInSlotPrices()
    {
        var snapshots = CalculateSnapshots(
            [Snapshot(1), Snapshot(2)],
            [Observation(1, 10, 5), Observation(2, 11, 5)]);

        var result = Assert.Single(CommodityStatistics.CalculateSlots(snapshots, [Slot(8)]));

        Assert.Equal(new CommoditySlotStatistics(Slot(8), 10.5m, 10.5m, 10.5m, 10.5m, 2, 5m), result);
    }

    [Fact]
    public void SlotsUseUpstreamTimeWithDownloadTimeAsFallback()
    {
        var snapshots = CalculateSnapshots(
            [Snapshot(1, Utc(9, 5), Utc(8, 55)), Snapshot(2, Utc(9, 10))],
            [Observation(1, 10, 1), Observation(2, 20, 1)]);

        Assert.Collection(snapshots,
            first => Assert.Equal(Utc(8, 55), first.SnapshotUtc),
            second => Assert.Equal(Utc(9, 10), second.SnapshotUtc));
        Assert.All(snapshots, snapshot => Assert.Equal(DateTimeKind.Utc, snapshot.SnapshotUtc.Kind));
        Assert.Collection(CommodityStatistics.CalculateSlots(snapshots, [Slot(8), Slot(9)]),
            first => Assert.Equal(new CommoditySlotStatistics(Slot(8), 10, 10, 10, 10, 1, 1), first),
            second => Assert.Equal(new CommoditySlotStatistics(Slot(9), 20, 20, 20, 20, 1, 1), second));
    }

    [Fact]
    public void DistinctSnapshotsWithIdenticalObservationsCountAtBothSameAndDifferentTimes()
    {
        var snapshots = CalculateSnapshots(
            [Snapshot(1), Snapshot(2), Snapshot(3, Utc(8, 30))],
            [Observation(1, 10, 2), Observation(2, 10, 2), Observation(3, 10, 2)]);

        Assert.Equal(new long[] { 1, 2, 3 }, snapshots.Select(snapshot => snapshot.SnapshotId));
        var result = Assert.Single(CommodityStatistics.CalculateSlots(snapshots, [Slot(8)]));
        Assert.Equal(3, result.SnapshotCount);
        Assert.Equal(2m, result.AverageListedUnits);
    }

    [Fact]
    public void OnlyTheSelectedRegionHouseAndItemContribute()
    {
        var result = Assert.Single(CalculateSnapshots(
            [Snapshot(1), Snapshot(2, houseId: 99), Snapshot(3, region: "us"), Snapshot(4)],
            [
                Observation(1, 10, 2), Observation(1, 1, 50, itemId: 101),
                Observation(2, 2, 50), Observation(3, 3, 50), Observation(4, 4, 50, itemId: 101),
                Observation(5, 5, 50)
            ]));

        Assert.Equal(new CommoditySnapshotStatistics(1, Utc(8, 5), 10, 10, 10, 10, 2), result);
    }

    [Fact]
    public void MondaySlotsHaveSeparateMediansCountsAndAverageSupply()
    {
        var snapshots = CalculateSnapshots(
            [Snapshot(1), Snapshot(2, Utc(8, 25)), Snapshot(3, Utc(8, 45)), Snapshot(4, Utc(9, 15))],
            [Observation(1, 30, 100), Observation(2, 10, 2), Observation(3, 20, 6), Observation(4, 40, 3)]);

        Assert.Equal(new CommoditySlotStatistics[]
        {
            new(Slot(8), 20, 20, 20, 20, 3, 36),
            new(Slot(9), 40, 40, 40, 40, 1, 3)
        }, CommodityStatistics.CalculateSlots(snapshots, [Slot(8), Slot(9)]));
    }

    [Fact]
    public void BoundarySnapshotBelongsToTheSlotStartingAtThatTimeAndEmptySlotsAreOmitted()
    {
        var snapshots = CalculateSnapshots(
            [Snapshot(1, Utc(9)), Snapshot(2, Utc(10))],
            [Observation(1, 10, 1), Observation(2, 20, 1)]);

        var result = Assert.Single(CommodityStatistics.CalculateSlots(snapshots, [Slot(8), Slot(9), Slot(11)]));
        Assert.Equal(new CommoditySlotStatistics(Slot(9), 10, 10, 10, 10, 1, 1), result);
    }

    [Fact]
    public void EvenSlotMedianWeightsOnlyTheTwoMiddleSnapshots()
    {
        var snapshots = CalculateSnapshots(
            [Snapshot(1), Snapshot(2), Snapshot(3), Snapshot(4)],
            [Observation(1, 10, 50), Observation(2, 20, 1), Observation(3, 30, 3), Observation(4, 40, 11)]);

        var result = Assert.Single(CommodityStatistics.CalculateSlots(snapshots, [Slot(8)]));
        Assert.Equal(new CommoditySlotStatistics(Slot(8), 27.5m, 27.5m, 27.5m, 27.5m, 4, 16.25m), result);
    }

    [Fact]
    public void SlotMediansOrderEachPriceMetricIndependently()
    {
        var snapshots = CalculateSnapshots(
            [Snapshot(1), Snapshot(2), Snapshot(3)],
            [
                Observation(1, 1, 1), Observation(1, 40, 24), Observation(1, 90, 75),
                Observation(2, 10, 5), Observation(2, 20, 95),
                Observation(3, 5, 1), Observation(3, 30, 4), Observation(3, 100, 95)
            ]);

        var result = Assert.Single(CommodityStatistics.CalculateSlots(snapshots, [Slot(8)]));
        Assert.Equal(new CommoditySlotStatistics(Slot(8), 5, 30, 40, 90, 3, 100), result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TiedPricesAreOrderedByTimeThenSnapshotId(bool differentTimes)
    {
        long heavierId = differentTimes ? 1 : 2;
        long lighterId = differentTimes ? 2 : 1;
        var snapshots = CalculateSnapshots(
            [Snapshot(heavierId, Utc(8, 10)), Snapshot(lighterId, Utc(8, differentTimes ? 5 : 10)),
                Snapshot(3), Snapshot(4)],
            [Observation(heavierId, 20, 3), Observation(lighterId, 20, 1),
                Observation(3, 30, 1), Observation(4, 40, 1)]);

        var result = Assert.Single(CommodityStatistics.CalculateSlots(snapshots, [Slot(8)]));
        Assert.Equal(22.5m, result.MedianUnitPrice);
    }

    [Fact]
    public void LargePriceAndQuantityValuesDoNotOverflowWeightedMedian()
    {
        var snapshots = CalculateSnapshots(
            [Snapshot(1), Snapshot(2)],
            [
                Observation(1, long.MaxValue - 1, long.MaxValue),
                Observation(2, long.MaxValue, long.MaxValue)
            ]);

        var result = Assert.Single(CommodityStatistics.CalculateSlots(snapshots, [Slot(8)]));
        Assert.Equal(long.MaxValue - 0.5m, result.MedianUnitPrice);
        Assert.Equal((decimal)long.MaxValue, result.AverageListedUnits);
    }

    private static IReadOnlyList<CommoditySnapshotStatistics> CalculateSnapshots(
        CommoditySnapshot[] snapshots,
        CommodityObservation[] observations)
        => CommodityStatistics.CalculateSnapshots(snapshots, observations, Region, HouseId, ItemId);

    private static CommoditySnapshot Snapshot(
        long id, DateTime? downloadedUtc = null, DateTime? upstreamUtc = null,
        int houseId = HouseId, string region = Region)
        => new()
        {
            Id = id,
            Region = region,
            HouseId = houseId,
            HouseName = "Test house",
            Ruleset = 15,
            DownloadedUtc = downloadedUtc ?? Utc(8, 5),
            UpstreamSnapshotUtc = upstreamUtc
        };

    private static CommodityObservation Observation(long snapshotId, long price, long quantity, int itemId = ItemId)
        => new() { SnapshotId = snapshotId, ItemId = itemId, UnitPriceCopper = price, Quantity = quantity };

    private static UtcSlot Slot(int hour) => new(Utc(hour), Utc(hour + 1));

    private static DateTime Utc(int hour, int minute = 0)
        => new(2026, 12, 7, hour, minute, 0, DateTimeKind.Utc);
}
