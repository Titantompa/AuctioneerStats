namespace Core.Data.Entities;

public sealed class AuctionImportCycle
{
    public long Id { get; set; }
    public required DateTime StartedUtc { get; init; }
    public DateTime? FinishedUtc { get; set; }
    public AuctionImportCycleStatus Status { get; set; }
    public List<AuctionHouseImport> Houses { get; init; } = [];
}

public enum AuctionImportCycleStatus
{
    Pending,
    Completed,
    TokenUnavailable,
    RateLimited
}

public sealed class AuctionHouseImport
{
    public long Id { get; set; }
    public required long CycleId { get; init; }
    public required string Region { get; init; }
    public required int Ruleset { get; init; }
    public required int HouseId { get; init; }
    public required string HouseName { get; init; }
    public AuctionHouseImportStatus Status { get; set; }
    public int? HttpStatus { get; set; }
    public int? ListingsProcessed { get; set; }
    public int? ObservationsSaved { get; set; }
    public long? DownloadBytes { get; set; }
    public long ElapsedMilliseconds { get; set; }
}

public enum AuctionHouseImportStatus
{
    Imported,
    Unchanged,
    Failed
}
