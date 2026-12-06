namespace AuctioneerStats.Services.Models;

public readonly record struct UtcStatisticsSlot(DateTime StartUtc, DateTime EndUtc);

public sealed record AuctionSlotStatistics(
    UtcStatisticsSlot Slot,
    decimal MinUnitPrice,
    decimal P5UnitPrice,
    decimal P25UnitPrice,
    decimal MedianUnitPrice,
    int SnapshotCount,
    double AvgListedUnits);
