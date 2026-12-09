namespace AuctioneerStats.Data.Entities;

public sealed class FactionScanCoverage
{
    public int FactionId { get; set; }
    public Faction Faction { get; set; } = null!;
    public int ImportedFileId { get; set; }
    public ImportedFile ImportedFile { get; set; } = null!;
}
