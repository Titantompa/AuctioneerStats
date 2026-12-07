using System.Diagnostics;
using AuctioneerStats.Services;
using AuctioneerStats.Services.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace AuctioneerStats.Components.Shared;

public partial class ScanUpload : IAsyncDisposable
{
    private const long MaxFileSize = 100 * 1024 * 1024;
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<FileResult> results = [];
    private ElementReference dropZone;
    private IJSObjectReference? module;
    private TimeZoneInfo? browserTimeZone;
    private bool isReady;
    private bool isImporting;
    private IBrowserFile? currentFile;
    private int currentPosition;
    private int batchSize;
    private ScanImportProgress progress;

    [Inject] private IScanImportService ImportService { get; set; } = default!;
    [Inject] private ScanUploadUpdates UploadUpdates { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ILogger<ScanUpload> Logger { get; set; } = default!;
    [Parameter] public EventCallback<CancellationToken> OnBatchCompleted { get; set; }
    [Parameter] public EventCallback<CancellationToken> OnFileCompleted { get; set; }
    [Parameter] public EventCallback<TimeZoneInfo?> OnBrowserTimeZoneResolved { get; set; }

    private string PhaseLabel => progress.Phase switch
    {
        ScanImportPhase.Parsing => "Parsing scan…",
        ScanImportPhase.Importing => "Saving auction records…",
        _ => "Uploading file…"
    };

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        module = await JS.InvokeAsync<IJSObjectReference>("import", "./Components/Shared/ScanUpload.razor.js");
        var timeZoneId = await module.InvokeAsync<string?>("initialize", dropZone);
        if (timeZoneId is not null && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var resolved))
        {
            browserTimeZone = resolved;
            await OnBrowserTimeZoneResolved.InvokeAsync(resolved);
        }

        isReady = true;
        StateHasChanged();
    }

    private async Task ImportFilesAsync(InputFileChangeEventArgs args)
    {
        if (isImporting || !isReady || args.FileCount == 0)
        {
            return;
        }

        isImporting = true;
        var cancellationToken = lifetime.Token;
        var files = args.GetMultipleFiles(args.FileCount);
        batchSize = files.Count;

        try
        {
            for (var index = 0; index < files.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                currentFile = files[index];
                currentPosition = index + 1;
                progress = new(ScanImportPhase.Uploading, Total: currentFile.Size);
                results.Add(await ImportFileAsync(currentFile, cancellationToken));
                currentFile = null;
                StateHasChanged();
                await Task.Yield();
                await UploadUpdates.NotifyFileCompletedAsync(cancellationToken);
                await OnFileCompleted.InvokeAsync(cancellationToken);
            }

            await OnBatchCompleted.InvokeAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            currentFile = null;
            isImporting = false;
        }
    }

    private async Task<FileResult> ImportFileAsync(IBrowserFile file, CancellationToken cancellationToken)
    {
        if (!file.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
        {
            return new(file.Name, Error: "Choose a .lua scan file.");
        }

        if (file.Size > MaxFileSize)
        {
            return new(file.Name, Error: "This file exceeds the 100 MiB limit.");
        }

        StateHasChanged();
        await Task.Yield();
        var timer = Stopwatch.StartNew();
        try
        {
            await using var stream = file.OpenReadStream(MaxFileSize, cancellationToken);
            var result = await ImportService.ImportFileAsync(stream, file.Name, cancellationToken,
                update => UpdateProgressAsync(update, file.Size));
            return new(file.Name, result, timer.Elapsed);
        }
        catch (UnsupportedScanVersionException exception)
        {
            return new(file.Name, Error: $"Scan version {exception.DetectedVersion} is unsupported. Use version 1.4.");
        }
        catch (InvalidDataException exception)
        {
            return new(file.Name, Error: $"Invalid scan file. {exception.Message}");
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Logger.LogError(exception, "Could not import {FileName}.", file.Name);
            return new(file.Name, Error: "The import failed. Try uploading this file again.");
        }
    }

    private async Task UpdateProgressAsync(ScanImportProgress update, long fileSize)
    {
        if (update.Phase == ScanImportPhase.Uploading)
        {
            // A large file arrives in many chunks. Render only when the displayed percentage changes.
            if (fileSize == 0 || update.Completed * 100 / fileSize == progress.Completed * 100 / fileSize)
            {
                return;
            }

            update = update with { Total = fileSize };
        }

        progress = update;
        StateHasChanged();
        await Task.Yield();
    }

    private static string FormatFactions(IReadOnlyList<string> factions) =>
        factions.Count == 0 ? "None" : string.Join(", ", factions.Select(faction => faction.TrimStart('_')));

    public async ValueTask DisposeAsync()
    {
        await lifetime.CancelAsync();
        lifetime.Dispose();
        if (module is not null)
        {
            try
            {
                await module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }

    private sealed record FileResult(string FileName, ImportResult? Result = null, TimeSpan Elapsed = default,
        string? Error = null)
    {
        public string CssClass => Error is not null ? "result-error" : Result?.IsDuplicate == true ? "result-duplicate" : "";
    }
}
