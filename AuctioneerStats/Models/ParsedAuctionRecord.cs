namespace AuctioneerStats.Models;

/// <summary>
/// DTO to hold parsed auction records extracted from AucScanData.lua tuples.
/// </summary>
public class ParsedAuctionRecord
{
    // Index 1 → ItemLink (string, e.g., "item:253667|cnIQ1|...")
    public string ItemLink { get; set; } = null!;

    // Index 2 → ItemLevel (int)
    public int ItemLevel { get; set; }

    // Index 3 → ItemType (e.g., "Trade Goods", "Consumable" - extracted from |cnIQ#| prefix)
    public int ItemType { get; set; }

    // Index 4 → ItemSubType (1=cloth, 2=mail, 3=mail, 7=plate, 11=cloth, etc.)
    public int ItemSubType { get; set; }

    // Index 5 → nil (unused in our model)

    // Index 6 → Price (copper base price)

    // Index 7 → nil (unused)

    // Index 8 → ScannedTimestamp (Unix epoch seconds as long)
    public long ScannedTimestamp { get; set; }

    // Index 9 → ItemName (the item's display name)
    public string ItemName { get; set; } = null!;

    // Index 10 → nil (unused)

    // Index 11 → Quantity (stack size, e.g., 1=stack, 25=trade goods stack)
    public int Quantity { get; set; }

    // Index 12-13 → false, nil (unused flags)

    // Index 14 → MinBid (unused minimum copper bid)

    // Index 15 → nil (unused)

    // Index 16 → nil (unused)

    // Index 17 → BuyoutPrice (copper buyout price, 0 if not available)
    public long BuyoutPrice { get; set; }

    // Index 18 → nil (unused)

    // Index 19 → nil (unused)

    // Index 20 → empty string or seller name (if present)
    public string SellerName { get; set; } = "";

    // Index 21 → nil (unused)

    // Index 22 → nil (unused)

    // Index 23 → base numeric item id
    public int ItemId { get; set; }
    
    // Index 24 → additional tuple data, captured in RawJsonTuple

    // The original tuple string, stored for debugging
    public string RawJsonTuple { get; set; } = null!;
}
