namespace AuctioneerStats.Services.Models;

public sealed record ItemSnapshotHistory(DateTime EarliestUtc, DateTime LatestUtc, bool SeenInLastThreeDays);
