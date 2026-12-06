namespace AuctioneerStats.Services.Models;

public enum ImportStatus
{
    Success,
    Duplicate
}

public sealed record ImportResult(ImportStatus ImportStatus, int RecordsImported, DuplicateFileDetails? DuplicateInfo = null)
{
    public int RecordsDropped { get; init; }
    public IReadOnlyList<string> ImportedFactions { get; init; } = [];
    public DateTime? LatestScannedAt { get; init; }
    public bool IsDuplicate => ImportStatus == ImportStatus.Duplicate;
}
