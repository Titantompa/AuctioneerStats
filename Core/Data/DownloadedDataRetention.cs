namespace Core.Data;

public static class DownloadedDataRetention
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    public static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(1);
}
