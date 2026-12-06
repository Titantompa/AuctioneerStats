namespace AuctioneerStats.Models;

public sealed record ParsedScan(string FileVersion, IReadOnlyList<ParsedAuctionRecord> Records);
