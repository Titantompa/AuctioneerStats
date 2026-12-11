using System.Net;
using System.Text.RegularExpressions;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoTest;

public sealed class AuctionImportHistoryHttpTests : IDisposable
{
    private readonly DirectoryInfo _storage = Directory.CreateTempSubdirectory("wowahstats-import-history-tests-");

    [Fact]
    public async Task HistoryRequiresSignInAndPagesRecentCyclesWithHouseMetrics()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await using var app = new HistoryApp(_storage.FullName, db.Database.GetConnectionString()!);
        using var client = app.CreateHttpsClient();
        using var anonymous = await client.GetAsync("/import-history");
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.Equal("/sign-in", anonymous.Headers.Location?.OriginalString);

        await app.SeedSessionAsync(client);
        Assert.Contains("No recorded auction import attempts", await client.GetStringAsync("/import-history"));

        var now = DateTime.UtcNow;
        var cycles = Enumerable.Range(0, 51).Select(i => new AuctionImportCycle
        {
            StartedUtc = now.AddMinutes(-30 * i),
            FinishedUtc = now.AddMinutes(-30 * i),
            Status = AuctionImportCycleStatus.Completed
        }).ToArray();
        var expired = new AuctionImportCycle { StartedUtc = now.AddDays(-31) };
        db.AuctionImportCycles.AddRange(cycles);
        db.AuctionImportCycles.Add(expired);
        await db.SaveChangesAsync();
        db.AuctionHouseImports.AddRange(
            House(cycles[0], "Newest house"), House(cycles[^1], "Oldest house"), House(expired, "Expired house"));
        await db.SaveChangesAsync();

        var firstPage = await client.GetStringAsync("/import-history");
        Assert.Equal(50, Regex.Matches(firstPage, @"<details\b").Count);
        Assert.Contains("Newest house", firstPage);
        Assert.Contains("EU / 15", firstPage);
        Assert.Contains("512 B", firstPage);
        Assert.Contains("275 ms", firstPage);
        Assert.Contains("href=\"/import-history?page=2\"", firstPage);
        Assert.DoesNotContain("Oldest house", firstPage);

        var secondPage = await client.GetStringAsync("/import-history?page=2");
        Assert.Single(Regex.Matches(secondPage, @"<details\b"));
        Assert.Contains("Oldest house", secondPage);
        Assert.DoesNotContain("Newest house", secondPage);
        Assert.DoesNotContain("Expired house", secondPage);
        Assert.DoesNotContain(">Older</a>", secondPage);
    }

    private static AuctionHouseImport House(AuctionImportCycle cycle, string name) => new()
    {
        CycleId = cycle.Id,
        Region = "EU",
        Ruleset = 15,
        HouseId = 123,
        HouseName = name,
        Status = AuctionHouseImportStatus.Imported,
        HttpStatus = 200,
        ListingsProcessed = 12,
        ObservationsSaved = 3,
        DownloadBytes = 512,
        ElapsedMilliseconds = 275
    };

    public void Dispose() => _storage.Delete(recursive: true);

    private sealed class HistoryApp(string directory, string connectionString) : TestWebApp(directory)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(connectionString));
            });
        }
    }
}
