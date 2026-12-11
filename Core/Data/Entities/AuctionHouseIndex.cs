namespace Core.Data.Entities;

public sealed class AuctionHouseIndex
{
    public long Id { get; set; }
    public required string Region { get; init; }
    public required int Ruleset { get; init; }
    public required DateTime DownloadedUtc { get; init; }
    public List<AuctionHouseIndexEntry> Houses { get; init; } = [];
}

public sealed class AuctionHouseIndexEntry
{
    public long IndexId { get; set; }
    public required int HouseId { get; init; }
    public required string Name { get; init; }
}
