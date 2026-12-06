namespace AuctioneerStats.Models;

public sealed record ParsedAuctionRecord(
    string FactionName,
    string ItemLink,
    int ItemId,
    int ItemLevel,
    int ItemType,
    int ItemSubType,
    DateTime ScannedTimestamp,
    string ItemName,
    int Quantity,
    long BuyoutPrice,
    string? SellerName,
    string RawJsonTuple)
{
    public long MinBid { get; init; }
}
