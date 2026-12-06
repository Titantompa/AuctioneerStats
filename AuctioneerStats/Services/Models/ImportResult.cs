namespace AuctioneerStats.Services.Models;

public enum ImportStatus
{
    Success,
    Duplicate
}

public sealed record ImportResult(ImportStatus ImportStatus, int RecordsImported, DuplicateFileDetails? DuplicateInfo = null)
{
    public bool IsDuplicate => ImportStatus == ImportStatus.Duplicate;
}
