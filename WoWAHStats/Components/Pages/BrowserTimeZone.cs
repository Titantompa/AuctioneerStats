using Microsoft.JSInterop;

namespace WoWAHStats.Components.Pages;

internal static class BrowserTimeZone
{
    public static async Task<TimeZoneInfo?> ResolveAsync(IJSRuntime js)
    {
        try
        {
            await using var module = await js.InvokeAsync<IJSObjectReference>("import", "./js/timeZone.js");
            var id = await module.InvokeAsync<string?>("getBrowserTimeZone");
            return string.IsNullOrWhiteSpace(id) ? null : TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is JSException or OperationCanceledException
            or TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }
}
