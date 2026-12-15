namespace Core.Data.Entities;

public sealed class RecipeProfitCache
{
    public long Id { get; set; }
    public required string Namespace { get; init; }
    public required string Locale { get; init; }
    public int RecipeId { get; init; }
    public required string Region { get; init; }
    public int HouseId { get; init; }
    public required string ViewKey { get; init; }
    public DateTime CalculatedUtc { get; init; }
    public required string ResultJson { get; init; }
    public List<RecipeProfitInterval> Intervals { get; } = [];
    public List<RecipeProfitItem> Items { get; } = [];
}

public sealed class RecipeProfitInterval
{
    public long CacheId { get; private set; }
    public DateTime StartUtc { get; init; }
    public DateTime EndUtc { get; init; }
}

public sealed class RecipeProfitItem
{
    public long CacheId { get; private set; }
    public int ItemId { get; init; }
}
