namespace AuctioneerStats.Services.Models;

public sealed record AuctionSnapshotStatistics(
    int ImportedFileId,
    DateTime LastScannedTimestamp,
    decimal MinUnitPrice,
    decimal P5UnitPrice,
    decimal P25UnitPrice,
    decimal MedianUnitPrice,
    long TotalListedUnits);
