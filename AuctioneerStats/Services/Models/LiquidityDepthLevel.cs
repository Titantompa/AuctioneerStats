namespace AuctioneerStats.Services.Models;

public sealed record LiquidityDepthLevel(
    decimal UnitPrice,
    decimal LowestUnitPrice,
    int AuctionCount,
    long UnitsAtLevel,
    long CumulativeUnits,
    decimal CumulativeCostCopper,
    decimal PercentOfTotalSupply);
