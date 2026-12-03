namespace AuctioneerStats.Models;

/// <summary>
/// DTO to hold parsed auction records extracted from Lua tuple arrays.
/// </summary>
public class ParsedAuctionRecord
{
    // Index 1 → ItemLink (string), extract numeric IdId from item:(\d+)
    public string ItemLink { get; set; } = null!;

    // Index 2 → ItemLevel (int)
    public int ItemLevel { get; set; }

    // Index 3 → ItemType (e.g., "Trade Goods", "Consumable")
    public string ItemType { get; set; } = null!;

    // Index 4 → ItemSubType (e.g., "Cloth", "Herb")
    public string ItemSubType { get; set; } = null!;

    // Index 6 → Price (copper value)
    public long Price { get; set; }

    // Index 8 → FirstSeenTimestamp (Unix epoch seconds as long, stored as-is for debugging)
    public long FirstSeenTimestamp { get; set; }

    // Index 9 → ItemName
    public string ItemName { get; set; } = null!;

    // Index 11 → Quantity (stack size)
    public int Quantity { get; set; }

    // Index 14 → MinBid (copper)
    public long MinBid { get; set; }

    // Index 16 → BuyoutPrice (copper)
    public long BuyoutPrice { get; set; }

    // Index 20 → SellerName (if string/non-nil, otherwise null)
    public string? SellerName { get; set; }

    // The original tuple string, stored for debugging
    public string RawJsonTuple { get; set; } = null!;
}
