namespace AuctioneerStats.Data.Entities;

public sealed class ImportedFile
{
    public int Id { get; set; }
    public string? FileHash { get; set; }
    public string? FileVersion { get; set; }
    public string OriginalFileName { get; set; } = "";
    public long FileSizeBytes { get; set; }
    public DateTime ImportedAt { get; set; }
    public DateTime? EarliestScannedAt { get; set; }
    public DateTime? LatestScannedAt { get; set; }
    public int RecordsImported { get; set; }
    public bool Succeeded { get; set; }
}
