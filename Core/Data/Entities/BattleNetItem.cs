namespace Core.Data.Entities;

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
