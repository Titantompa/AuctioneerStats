namespace Core.Data.Entities;

public sealed class CommoditySnapshot
{
    public long Id { get; set; }
    public required string Region { get; init; }
    public required int Ruleset { get; init; }
    public required int HouseId { get; init; }
    public required string HouseName { get; init; }
    public required DateTime DownloadedUtc { get; init; }
    public DateTime? UpstreamSnapshotUtc { get; init; }
    public string? ETag { get; init; }
    public List<CommodityObservation> Observations { get; init; } = [];
}

public sealed class CommodityObservation
{
    public long SnapshotId { get; set; }
    public required int ItemId { get; init; }
    public required long UnitPriceCopper { get; init; }
    public required long Quantity { get; init; }
}
