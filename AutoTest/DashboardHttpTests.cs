using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using AutoTest.Utils;
using Microsoft.EntityFrameworkCore;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task DashboardReflectsSavedSnapshotsAndRetention()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "another-user", ("eu", 15), ("eu", 1));

        var firstRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var importRound = 1;
        using var provider = new SimulatedBattleNet(request =>
        {
            var path = request.RequestUri!.GetLeftPart(UriPartial.Path);
            if (path == EuPvp)
            {
                return Json(Index());
            }
            if (path == EuRpPvp)
            {
                return Json(Index((123, "Alliance Auction House"), (124, "Horde Auction House")));
            }
            if (importRound == 1)
            {
                var response = Json("""
                    {"auctions":[{"item":{"id":765},"unit_price":100,"quantity":7},
                                 {"item":{"id":765},"unit_price":150,"quantity":2}]}
                    """);
                response.Headers.ETag = new("\"first\"");
                return response;
            }
            if (importRound == 2 && path == EuRpPvp + "124/commodities")
            {
                var response = Json("""{"auctions":[]}""");
                response.Headers.ETag = new("\"empty\"");
                return response;
            }

            Assert.NotEmpty(request.Headers.IfNoneMatch);
            return new HttpResponseMessage(importRound == 3 && path == EuRpPvp + "124/commodities"
                ? HttpStatusCode.ServiceUnavailable
                : HttpStatusCode.NotModified);
        }, beforeAuctionResponse: (_, cancellationToken) => firstRequest.Task.WaitAsync(cancellationToken));

        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, runCleanup: true);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        var empty = await client.GetStringAsync("/");
        AssertMetrics(empty, 0, 0);
        Assert.Matches(@"Last Import:\s*Never", empty);
        Assert.Contains("Auction data will appear after the first Battle.net import.", empty);
        Assert.Contains("href=\"/import-history\"", empty);

        firstRequest.SetResult();
        await WaitForAuditAsync(db, Finished, 1);
        var firstImport = await client.GetStringAsync("/");
        AssertMetrics(firstImport, 1, 2);
        AssertLastImport(firstImport, app.Clock.GetUtcNow().UtcDateTime);
        Assert.DoesNotContain("No snapshots imported", firstImport);

        importRound = 2;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 2);
        var lastSavedUtc = app.Clock.GetUtcNow().UtcDateTime;
        var withEmptySnapshot = await ReloadWithFreshSessionAsync();
        AssertMetrics(withEmptySnapshot, 1, 3);
        AssertLastImport(withEmptySnapshot, lastSavedUtc);

        importRound = 3;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 3);
        var afterFailedAndUnchanged = await ReloadWithFreshSessionAsync();
        AssertMetrics(afterFailedAndUnchanged, 1, 3);
        AssertLastImport(afterFailedAndUnchanged, lastSavedUtc);
        var history = await client.GetStringAsync("/import-history");
        Assert.Contains("HTTP 304", history);
        Assert.Contains("HTTP 503", history);
        AssertLastImport(history, lastSavedUtc);

        await db.BattleNetUserDomains.ExecuteDeleteAsync();
        await WaitForCleanupTimerAsync(app.Clock);
        app.Clock.Advance(TimeSpan.FromDays(30));
        await WaitForCleanupTimerAsync(app.Clock);
        var afterCleanup = await ReloadWithFreshSessionAsync();
        AssertMetrics(afterCleanup, 0, 0);
        Assert.Matches(@"Last Import:\s*Never", afterCleanup);

        async Task<string> ReloadWithFreshSessionAsync()
        {
            client.DefaultRequestHeaders.Remove("Cookie");
            await app.SeedSessionAsync(client);
            return await client.GetStringAsync("/");
        }

        static void AssertMetrics(string html, int trackedItems, int snapshots)
        {
            Assert.Matches($@"<dt>Tracked Items</dt>\s*<dd>{trackedItems}</dd>", html);
            Assert.Matches($@"<dt>Imported Snapshots</dt>\s*<dd>{snapshots}</dd>", html);
            Assert.Matches(@"<dt>Users</dt>\s*<dd>2</dd>", html);
        }

        static void AssertLastImport(string html, DateTime utc)
        {
            var instant = HtmlEncoder.Default.Encode(utc.ToString("O", CultureInfo.InvariantCulture));
            var display = utc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
            Assert.Matches($"""<span class="import-status">\s*Last Import:\s*<!--Blazor:[^>]*-->\s*<time datetime="{instant}">{display}</time>""",
                html);
        }
    }
}
