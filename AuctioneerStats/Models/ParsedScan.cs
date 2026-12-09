namespace AuctioneerStats.Models;

public sealed record ParsedScan(string FileVersion, IReadOnlyList<ParsedAuctionRecord> Records)
{
    public IReadOnlyCollection<string> CoveredFactions { get; init; } = [];
}
