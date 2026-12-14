namespace Core.Data.Entities;

public sealed class ScreenerSlotStatCache
{
    public long Id { get; set; }
    public required string Region { get; init; }
    public required int HouseId { get; init; }
    public required int ItemId { get; init; }
    public required DateTime StartUtc { get; init; }
    public required DateTime EndUtc { get; init; }
    public required long LowestHourlyP5Copper { get; init; }
    public required long HighestHourlyP5Copper { get; init; }
    public decimal? SpreadPercentage { get; init; }
    public long? MedianHourlyP5Copper { get; set; }
}
