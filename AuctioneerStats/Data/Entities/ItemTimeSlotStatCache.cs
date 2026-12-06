namespace AuctioneerStats.Data.Entities;

public sealed class ItemTimeSlotStatCache
{
    public long Id { get; set; }
    public int FactionId { get; set; }
    public Faction Faction { get; set; } = null!;
    public int ItemId { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }

    public long MinUnitPrice { get; set; }
    public long P5UnitPrice { get; set; }
    public long P25UnitPrice { get; set; }
    public long MedianUnitPrice { get; set; }
    public int SnapshotCount { get; set; }
    public double AvgListedUnits { get; set; }
}
