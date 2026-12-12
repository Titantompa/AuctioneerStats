using System.Diagnostics;
using AutoTest.Utils;
using Microsoft.EntityFrameworkCore;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    // Opt in with WOWAHSTATS_BROWSER_NODE pointing to Node with Playwright available.
    private sealed class BrowserFactAttribute : FactAttribute
    {
        public BrowserFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WOWAHSTATS_BROWSER_NODE")))
                Skip = "Set WOWAHSTATS_BROWSER_NODE to run the Playwright browser checks.";
        }
    }

    [BrowserFact]
    public async Task BrowserRestoresIntervalChoicesAndDetectsLocalTime()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await app.SeedSessionAsync(client);
        await SeedDashboardAsync(db);
        AddScreenerSnapshot(db, 20, May(8, 23), [Listing(7, 100, 4)]);
        await db.SaveChangesAsync();

        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("WOWAHSTATS_BROWSER_NODE")!)
        {
            RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { Path.Combine(AppContext.BaseDirectory, "intervals.cjs"), client.BaseAddress!.AbsoluteUri }
        };
        using var browser = Process.Start(start)!;
        var errors = browser.StandardError.ReadToEndAsync();
        await browser.StandardInput.WriteLineAsync(client.DefaultRequestHeaders.GetValues("Cookie").Single());
        browser.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try
        {
            await browser.WaitForExitAsync(timeout.Token);
        }
        finally
        {
            if (!browser.HasExited)
                browser.Kill(entireProcessTree: true);
        }
        Assert.True(browser.ExitCode == 0, await errors);
        Assert.True(await db.ItemTimeSlotStatCache.AnyAsync(row => row.ItemId == 7 && row.HouseId == 123));
    }
}
