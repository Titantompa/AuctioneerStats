namespace AuctioneerStats.Components.Shared;

public sealed class ScanUploadUpdates
{
    public event Func<CancellationToken, Task>? FileCompleted;

    public Task NotifyFileCompletedAsync(CancellationToken cancellationToken)
    {
        var handlers = FileCompleted?.GetInvocationList();
        return handlers is null
            ? Task.CompletedTask
            : Task.WhenAll(handlers.Cast<Func<CancellationToken, Task>>().Select(handler => handler(cancellationToken)));
    }
}
