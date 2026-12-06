namespace AuctioneerStats.Data.Entities;

public sealed class ScreenerSlotStatCache
{
    public long Id { get; set; }
    public int FactionId { get; set; }
    public Faction Faction { get; set; } = null!;
    public int ItemId { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }

    public long LowestHourlyP5UnitPrice { get; set; }
    public long HighestHourlyP5UnitPrice { get; set; }
    public decimal? SpreadPercentage { get; set; }
}
