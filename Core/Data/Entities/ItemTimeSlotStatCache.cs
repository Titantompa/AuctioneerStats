namespace Core.Data.Entities;

public sealed class ItemTimeSlotStatCache
{
    public long Id { get; set; }
    public required string Region { get; init; }
    public required int HouseId { get; init; }
    public required int ItemId { get; init; }
    public required DateTime StartUtc { get; init; }
    public required DateTime EndUtc { get; init; }
    public required long MinimumUnitPriceCopper { get; init; }
    public required long P5UnitPriceCopper { get; init; }
    public required long P25UnitPriceCopper { get; init; }
    public required long MedianUnitPriceCopper { get; init; }
    public required int SnapshotCount { get; init; }
    public required double AvgListedUnits { get; init; }
}
