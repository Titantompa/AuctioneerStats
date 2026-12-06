namespace AuctioneerStats.Services.Models;

public sealed record ScreenerSummary(
    UtcStatisticsSlot Lookback,
    long LowestHourlyP5UnitPrice,
    long HighestHourlyP5UnitPrice,
    decimal? SpreadPercentage);
