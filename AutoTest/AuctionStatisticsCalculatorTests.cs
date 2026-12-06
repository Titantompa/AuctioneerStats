using AuctioneerStats.Data.Entities;
using AuctioneerStats.Services;
using AuctioneerStats.Services.Models;

namespace AutoTest;

public sealed class AuctionStatisticsCalculatorTests
{
    private const int SelectedFaction = 1;
    private const int SelectedItem = 100;

    [Fact]
    public void CalculatesStackWeightedP5AndTotalSupply()
    {
        var snapshot = Assert.Single(Snapshots(Listing(10, 1), Listing(1_980, 99)));

        Assert.Equal(10m, snapshot.MinUnitPrice);
        Assert.Equal(20m, snapshot.P5UnitPrice);
        Assert.Equal(100L, snapshot.TotalListedUnits);
    }

    [Fact]
    public void SelectsPercentilesAtExactStackBoundaries()
    {
        var snapshot = Assert.Single(Snapshots(
            Listing(2_000, 50), Listing(750, 25), Listing(200, 20), Listing(25, 5)));

        Assert.Equal(100L, snapshot.TotalListedUnits);
        Assert.Equal(5m, snapshot.P5UnitPrice);
        Assert.Equal(10m, snapshot.P25UnitPrice);
        Assert.Equal(30m, snapshot.MedianUnitPrice);
    }

    [Fact]
    public void PreservesFractionalCopperInSnapshotsAndEvenSlotMedians()
    {
        var snapshots = Snapshots(Listing(1, 3), Listing(4, 3, fileId: 2, fileScanTime: Monday(8, 30)));
        var slot = Assert.Single(AuctionStatisticsCalculator.CalculateSlots(snapshots, [new(Monday(8), Monday(9))]));

        Assert.Equal(1m / 3m, snapshots[0].MedianUnitPrice);
        Assert.Equal(4m / 3m, snapshots[1].MedianUnitPrice);
        Assert.Equal(5m / 6m, slot.MedianUnitPrice);
        Assert.Equal(1m, decimal.Ceiling(slot.MedianUnitPrice));
    }

    [Fact]
    public void UsesMinimumForLowStockAndFiltersInvalidAndUnrelatedListings()
    {
        var snapshot = Assert.Single(Snapshots(
            Listing(5, 1), Listing(160, 8), Listing(0, 100), Listing(-1, 100), Listing(1, 0), Listing(1, -1),
            Listing(1, 100, factionId: 2), Listing(1, 100, itemId: 101)));

        Assert.Equal(9L, snapshot.TotalListedUnits);
        Assert.Equal(5m, snapshot.MinUnitPrice);
        Assert.Equal(5m, snapshot.P5UnitPrice);
        Assert.Equal(20m, snapshot.P25UnitPrice);
        Assert.Equal(20m, snapshot.MedianUnitPrice);
        Assert.Empty(Snapshots(Listing(0, 1), Listing(1, 0), Listing(1, 1, factionId: 2)));
    }

    [Fact]
    public void GroupsListingsFromOneFileAtTheFileScanTime()
    {
        var snapshots = Snapshots(
            Listing(10, 1, listingScanTime: Monday(0).AddHours(-1)),
            Listing(40, 2, listingScanTime: Monday(7)),
            Listing(90, 3, listingScanTime: Monday(7)));
        var snapshot = Assert.Single(snapshots);
        var slot = Assert.Single(AuctionStatisticsCalculator.CalculateSlots(snapshots,
            [new(Monday(0).AddHours(-1), Monday(8)), new(Monday(8), Monday(9))]));

        Assert.Equal(Monday(8), snapshot.LastScannedTimestamp);
        Assert.Equal(DateTimeKind.Utc, snapshot.LastScannedTimestamp.Kind);
        Assert.Equal(6L, snapshot.TotalListedUnits);
        Assert.Equal(20m, snapshot.MedianUnitPrice);
        Assert.Equal(Monday(8), slot.Slot.StartUtc);
    }

    [Fact]
    public void CountsRepeatedListingsAndDistinctFilesWithIdenticalScanTimes()
    {
        var originalListingTime = Monday(7);
        var snapshots = Snapshots(
            Listing(20, 2, fileId: 1, listingScanTime: originalListingTime),
            Listing(20, 2, fileId: 2, fileScanTime: Monday(8, 30), listingScanTime: originalListingTime),
            Listing(20, 2, fileId: 3, fileScanTime: Monday(8, 30), listingScanTime: originalListingTime));
        var slot = Assert.Single(AuctionStatisticsCalculator.CalculateSlots(snapshots, [new(Monday(8), Monday(9))]));

        Assert.Equal(new[] { 1, 2, 3 }, snapshots.Select(snapshot => snapshot.ImportedFileId));
        Assert.Equal(new[] { Monday(8), Monday(8, 30), Monday(8, 30) },
            snapshots.Select(snapshot => snapshot.LastScannedTimestamp));
        Assert.All(snapshots, snapshot => Assert.Equal(2L, snapshot.TotalListedUnits));
        Assert.Equal(3, slot.SnapshotCount);
    }

    [Fact]
    public void AggregatesPriceMetricsSeparatelyAndCalculatesAverageSupplyPerSlot()
    {
        var snapshots = Snapshots(
            Listing(10, 1, fileId: 1, fileScanTime: Monday(8, 5)),
            Listing(1_050, 21, fileId: 1, fileScanTime: Monday(8, 5)),
            Listing(100, 5, fileId: 2, fileScanTime: Monday(8, 25)),
            Listing(90, 3, fileId: 3, fileScanTime: Monday(8, 45)),
            Listing(140, 2, fileId: 4, fileScanTime: Monday(9, 15)));
        var early = new UtcStatisticsSlot(Monday(8), Monday(9));
        var late = new UtcStatisticsSlot(Monday(9), Monday(10));

        var slots = AuctionStatisticsCalculator.CalculateSlots(snapshots.Reverse(), [early, late]);

        Assert.Equal(new AuctionSlotStatistics(early, 20m, 30m, 30m, 30m, 3, 10d), slots[0]);
        Assert.Equal(new AuctionSlotStatistics(late, 70m, 70m, 70m, 70m, 1, 2d), slots[1]);
        Assert.Equal(2, slots.Count);
    }

    [Fact]
    public void IncludesSlotStartExcludesSlotEndAndOmitsEmptySlots()
    {
        var snapshots = Snapshots(Listing(10, 1),
            Listing(20, 1, fileId: 2, fileScanTime: Monday(9)),
            Listing(30, 1, fileId: 3, fileScanTime: Monday(10)));
        var early = new UtcStatisticsSlot(Monday(8), Monday(9));
        var late = new UtcStatisticsSlot(Monday(9), Monday(10));
        var empty = new UtcStatisticsSlot(Monday(7), Monday(8));

        var slots = AuctionStatisticsCalculator.CalculateSlots(snapshots, [early, late, empty]);

        Assert.Collection(slots,
            slot => Assert.Equal(new AuctionSlotStatistics(early, 10m, 10m, 10m, 10m, 1, 1d), slot),
            slot => Assert.Equal(new AuctionSlotStatistics(late, 20m, 20m, 20m, 20m, 1, 1d), slot));
        Assert.Empty(AuctionStatisticsCalculator.CalculateSlots([], [early]));
    }

    [Fact]
    public void WeightsEvenSlotMedianByTheSupplyOfTheTwoMiddleSnapshots()
    {
        var snapshots = Snapshots(Listing(10, 1), Listing(20, 1, fileId: 2),
            Listing(90, 3, fileId: 3), Listing(400, 10, fileId: 4));
        var slot = new UtcStatisticsSlot(Monday(8), Monday(9));

        var result = Assert.Single(AuctionStatisticsCalculator.CalculateSlots(snapshots, [slot]));

        Assert.Equal(new AuctionSlotStatistics(slot, 27.5m, 27.5m, 27.5m, 27.5m, 4, 3.75d), result);
    }

    [Theory]
    [InlineData(8, 1, 2)]
    [InlineData(9, 2, 1)]
    public void BreaksPriceTiesByFileScanTimeThenFileId(int secondScanMinute, int firstFileId, int secondFileId)
    {
        var snapshots = Snapshots(
            Listing(60, 3, fileId: secondFileId, fileScanTime: Monday(8, secondScanMinute)),
            Listing(20, 1, fileId: firstFileId, fileScanTime: Monday(8, 8)),
            Listing(30, 1, fileId: 3), Listing(40, 1, fileId: 4));
        var slot = new UtcStatisticsSlot(Monday(8), Monday(9));

        var result = Assert.Single(AuctionStatisticsCalculator.CalculateSlots(snapshots.Reverse(), [slot]));

        Assert.Equal(22.5m, result.MedianUnitPrice);
    }

    private static IReadOnlyList<AuctionSnapshotStatistics> Snapshots(params AuctionEntry[] listings) =>
        AuctionStatisticsCalculator.CalculateSnapshots(listings, SelectedFaction, SelectedItem);

    private static AuctionEntry Listing(long buyoutPrice, int quantity, int fileId = 1,
        DateTime? fileScanTime = null, DateTime? listingScanTime = null,
        int factionId = SelectedFaction, int itemId = SelectedItem) => new()
    {
        ImportedFileId = fileId,
        FactionId = factionId,
        ItemId = itemId,
        BuyoutPrice = buyoutPrice,
        Quantity = quantity,
        LastScannedTimestamp = fileScanTime ?? Monday(8),
        ScannedTimestamp = listingScanTime ?? fileScanTime ?? Monday(8)
    };

    private static DateTime Monday(int hour, int minute = 0) => new(2025, 1, 6, hour, minute, 0, DateTimeKind.Utc);
}
