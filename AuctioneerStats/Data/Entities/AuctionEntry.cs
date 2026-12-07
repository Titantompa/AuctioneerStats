namespace AuctioneerStats.Data.Entities;

public sealed class AuctionEntry
{
    public long Id { get; set; }
    public int FactionId { get; set; }
    public Faction Faction { get; set; } = null!;
    public int ImportedFileId { get; set; }
    public ImportedFile ImportedFile { get; set; } = null!;
    public int ItemId { get; set; }
    public int? ItemDataId { get; set; }
    public ItemData? ItemData { get; set; }
    public string ItemName { get; set; } = "";
    public int ItemType { get; set; }
    public int ItemSubType { get; set; }
    public int ItemLevel { get; set; }
    public int Quantity { get; set; }
    public long Price { get; set; }
    public long BuyoutPrice { get; set; }
    public DateTime ScannedTimestamp { get; set; }
    public DateTime LastScannedTimestamp { get; set; }
    public string? SellerName { get; set; }
}
