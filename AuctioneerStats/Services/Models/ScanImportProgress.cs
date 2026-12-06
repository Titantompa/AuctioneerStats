namespace AuctioneerStats.Services.Models;

public enum ScanImportPhase
{
    Uploading,
    Parsing,
    Importing
}

public readonly record struct ScanImportProgress(ScanImportPhase Phase, long Completed = 0, long? Total = null);
