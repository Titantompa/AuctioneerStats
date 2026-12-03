using System.ComponentModel.DataAnnotations.Schema;

namespace AuctioneerStats.Data.Entities;

public class AuctionEntry
{
    public long Id { get; set; }

    public int FactionId { get; set; }

    [ForeignKey("FactionId")]
    public Faction? Faction { get; set; }

    public int ImportedFileId { get; set; }
    [ForeignKey("ImportedFileId")]

    public ImportedFile? ImportedFile { get; set; }

    public int ItemId { get; set; }
    public string ItemName { get; set; } = "";
    public string ItemType { get; set; } = "";
    public string ItemSubType { get; set; } = "";
    public int ItemLevel { get; set; }
    public int Quantity { get; set; }
    public long Price { get; set; }
    public long MinBid { get; set; }
    public long BuyoutPrice { get; set; }

    public string? RawJsonTuple { get; set; }

    public DateTimeOffset ScannedAt { get; set; }
    public string? SellerName { get; set; }
}
