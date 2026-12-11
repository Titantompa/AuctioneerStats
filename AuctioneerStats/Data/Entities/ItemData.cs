namespace AuctioneerStats.Data.Entities;

public sealed class ItemData
{
    public int ItemId { get; set; }
    public string Name { get; set; } = "";
    public string Class { get; set; } = "";
    public string SubClass { get; set; } = "";
    public int ItemLevel { get; set; }
    public int? Quality { get; set; }
}
