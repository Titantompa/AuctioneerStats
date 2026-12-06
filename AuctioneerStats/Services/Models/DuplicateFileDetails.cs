namespace AuctioneerStats.Services.Models;

public sealed record DuplicateFileDetails(DateTime OriginalImportedAt, string OriginalFileName);
