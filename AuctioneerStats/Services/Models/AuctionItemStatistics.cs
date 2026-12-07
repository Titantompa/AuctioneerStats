namespace AuctioneerStats.Services.Models;

public sealed record AuctionItemStatistics(
    int ItemId,
    decimal MinUnitPrice,
    long TotalUnitsAvailable,
    ScreenerSummary ScreenerSummary);
