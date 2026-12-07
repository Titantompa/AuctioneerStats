namespace AuctioneerStats.Data.Entities;

public sealed class ImportedItemDatabase
{
    public string Fingerprint { get; set; } = "";
    public string? Etag { get; set; }
    public DateTime Timestamp { get; set; }
    public int NumItems { get; set; }
}
