namespace Core.Data.Entities;

public sealed class BattleNetItemClass
{
    public required string Namespace { get; init; }
    public required string Locale { get; init; }
    public int ClassId { get; init; }
    public required string Name { get; init; }
    public DateTime DownloadedUtc { get; init; }
    public bool SubclassesLoaded { get; set; }
    public List<BattleNetItemSubclass> Subclasses { get; } = [];
}

public sealed class BattleNetItemSubclass
{
    public string Namespace { get; private set; } = null!;
    public string Locale { get; private set; } = null!;
    public int ClassId { get; private set; }
    public int SubclassId { get; init; }
    public required string Name { get; init; }
}

public sealed class BattleNetItem
{
    public required string Namespace { get; set; }
    public required string Locale { get; set; }
    public int ItemId { get; set; }
    public long? MediaId { get; set; }
    public required string Name { get; set; }
    public int ClassId { get; set; }
    public int SubclassId { get; set; }
    public required string Quality { get; set; }
    public int BaseItemLevel { get; set; }
    public DateTime DownloadedUtc { get; set; }
    public long? PurchasePriceCopper { get; set; }
    public long? PurchaseQuantity { get; set; }
    public long? SellPriceCopper { get; set; }
    public DateTime? PricingCheckedUtc { get; set; }
}

public sealed class BattleNetMedia
{
    public required string Namespace { get; set; }
    public required string Locale { get; set; }
    public required string MediaType { get; set; }
    public long MediaId { get; set; }
    public string? IconUrl { get; set; }
    public DateTime DownloadedUtc { get; set; }
}
