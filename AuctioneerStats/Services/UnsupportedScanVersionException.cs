namespace AuctioneerStats.Services;

public sealed class UnsupportedScanVersionException(string detectedVersion)
    : Exception($"Scan file version {detectedVersion} is unsupported.")
{
    public string DetectedVersion { get; } = detectedVersion;
}
