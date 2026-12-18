using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    private const string EuropeanDustIcon = "https://example.test/dust-eu.png";
    private const string AmericanDustIcon = "https://example.test/dust-us.png";

    [Fact]
    public async Task DashboardFiltersByHouseAndLinksOnlyObservedCatalogItems()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        Assert.DoesNotContain("Market screener", await client.GetStringAsync("/?q=dust"));

        await SeedDashboardAsync(db);
        var blank = await client.GetStringAsync("/?q=%20%20&region=eu&houseId=123");
        Assert.Contains("Enter an item or recipe name", blank);
        Assert.Empty(await db.ScreenerSlotStatCache.ToListAsync());
        Assert.Empty(await db.RecipeProfitCache.ToListAsync());
        var alliance = await client.GetStringAsync("/?q=dUsT");
        Assert.Contains("Alliance Dust", alliance);
        Assert.Contains("Trade Goods", alliance);
        Assert.Contains("Herb", alliance);
        Assert.Contains("1 match", alliance);
        Assert.Contains("P5 spread", alliance);
        Assert.Contains("Sort recipes by", alliance);
        Assert.Matches(@"<dt>Tracked Items</dt>\s*<dd>8</dd>", alliance);
        Assert.Contains("wow-item-badge sm quality-artifact", alliance);
        Assert.Contains($"src=\"{EuropeanDustIcon}\" alt=\"\"", alliance);
        Assert.Contains("href=\"/item/1?region=eu&amp;houseId=123\"", alliance);
        Assert.DoesNotContain("Horde Dust", alliance);
        Assert.DoesNotContain("Unobserved Dust", alliance);
        Assert.DoesNotContain("Foreign Dust", alliance);
        Assert.DoesNotContain("/item/4?", alliance);
        Assert.Contains("No items matched", await client.GetStringAsync("/?q=horde"));
        Assert.Contains("No snapshots for this auction house", await client.GetStringAsync("/?q=dust&region=eu&houseId=999"));
        var horde = await client.GetStringAsync("/?q=dust&region=eu&houseId=113");
        Assert.Contains("Horde Dust", horde);
        Assert.Contains("wow-item-badge sm quality-common", horde);
        Assert.Contains("wow-item-icon\" aria-hidden=\"true\"", horde);
        Assert.DoesNotContain("data-wow-item-icon", horde);
        Assert.DoesNotContain("Alliance Dust", horde);
        var invalid = await client.GetStringAsync("/?q=expired");
        Assert.Contains("Expired Herb", invalid);
        Assert.Contains("Unavailable", invalid);

        foreach (var url in new[] { "/item/3", "/item/4", "/item/5?region=eu", "/item/9?region=eu", "/item/1?region=us" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url)).StatusCode);

        var detail = await client.GetStringAsync("/item/1");
        Assert.Contains("https://www.wowhead.com/forever/item=1", detail);
        Assert.Contains("Alliance Dust", detail);
        Assert.Contains("wow-item-badge lg quality-artifact", detail);
        Assert.Contains($"src=\"{EuropeanDustIcon}\" alt=\"\"", detail);
        Assert.Contains("Item level 42", detail);
        Assert.Contains("Item ID 1", detail);
        Assert.Contains("Alliance RP PVP", detail);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/item/1?region=eu&houseId=113")).StatusCode);
        Assert.Contains("No eligible statistics", await client.GetStringAsync("/item/6"));
        var choose = await client.GetStringAsync("/item/7");
        Assert.Contains("Choose an auction house", choose);
        Assert.DoesNotContain("Units available", choose);
        Assert.Matches("<h2[^>]*>Alliance RP PVP", await client.GetStringAsync("/item/7?region=eu&houseId=123"));
        Assert.Matches("<h2[^>]*>Horde PVP", await client.GetStringAsync("/item/7?region=eu&houseId=113"));
        var herbs = await client.GetStringAsync("/?q=herb");
        Assert.Contains("spread-badge high\">15%", herbs);
        Assert.Contains($"{14.99m}%", herbs);
        Assert.DoesNotContain($"high\">{14.99m}%", herbs);
        foreach (var url in new[] { "/item/2", "/item/6", "/item/8", "/?q=expired", "/?q=common" })
        {
            var fallback = await client.GetStringAsync(url);
            Assert.Contains("wow-item-icon\" aria-hidden=\"true\"", fallback);
            Assert.DoesNotContain("data-wow-item-icon", fallback);
        }

        db.AuctionHouses.Add(new AuctionHouse { Region = "us", HouseId = 123 });
        var regionalHerb = CatalogItem(7, "US Herb", 7, 9, "us");
        regionalHerb.MediaId = 101;
        db.BattleNetItems.Add(regionalHerb);
        db.BattleNetMedia.Add(DashboardMedia(101, AmericanDustIcon, region: "us"));
        AddScreenerSnapshot(db, 10, May(8), [Listing(7, 12, 1)], region: "us");
        await db.SaveChangesAsync();
        var us = await client.GetStringAsync("/item/7?region=us&houseId=123");
        Assert.Contains("US Herb", us);
        Assert.Contains(AmericanDustIcon, us);
        Assert.DoesNotContain(EuropeanDustIcon, us);
        Assert.Contains("Subclass 9", us);
        Assert.DoesNotContain("Trade Goods", us);
        var ambiguous = await client.GetStringAsync("/item/7?houseId=123");
        Assert.Contains("Choose an auction house", ambiguous);
        Assert.Contains("Shared Herb", ambiguous);
        Assert.Contains(EuropeanDustIcon, ambiguous);
        Assert.DoesNotContain(AmericanDustIcon, ambiguous);
        Assert.Matches(@"<dt>Tracked Items</dt>\s*<dd>8</dd>", await client.GetStringAsync("/"));
    }

    private static async Task SeedDashboardAsync(AppDbContext db)
    {
        db.BattleNetItemClasses.Add(new BattleNetItemClass
        {
            Namespace = "static-forever-eu", Locale = "en_GB", ClassId = 7, Name = "Trade Goods",
            DownloadedUtc = May(8), SubclassesLoaded = true,
            Subclasses = { new BattleNetItemSubclass { SubclassId = 9, Name = "Herb" } }
        });
        var allianceDust = CatalogItem(1, "Alliance Dust", 7, 9);
        allianceDust.Quality = "ARTIFACT";
        allianceDust.BaseItemLevel = 42;
        allianceDust.MediaId = 101;
        var hordeDust = CatalogItem(2, "Horde Dust", 7, 12);
        hordeDust.Quality = "UNKNOWN";
        hordeDust.MediaId = 102;
        var sharedHerb = CatalogItem(7, "Shared Herb", 7, 9);
        sharedHerb.MediaId = 101;
        var commonHerb = CatalogItem(8, "Common Herb", 7, 9);
        commonHerb.MediaId = 103;
        db.BattleNetItems.AddRange(allianceDust, hordeDust, sharedHerb, commonHerb,
            CatalogItem(3, "Unobserved Dust", 7, 12), CatalogItem(5, "Foreign Dust", 7, 12, "us"),
            CatalogItem(6, "Expired Herb", 7, 9), CatalogItem(9, "Wrong Locale Dust", 7, 9, locale: "en_US"));
        db.BattleNetMedia.AddRange(DashboardMedia(101, EuropeanDustIcon), DashboardMedia(103, ""),
            DashboardMedia(102, "https://example.test/other-region.png", region: "us"),
            DashboardMedia(102, "https://example.test/other-locale.png", locale: "en_US"),
            DashboardMedia(102, "https://example.test/other-type.png", mediaType: "mount"));
        db.AuctionHouses.AddRange(new AuctionHouse { Region = "eu", HouseId = 123 },
            new AuctionHouse { Region = "eu", HouseId = 113 });
        db.CommoditySnapshots.AddRange(
            Snapshot(113, "Horde PVP", 10, [Listing(2, 200, 3), Listing(7, 250, 12)]),
            Snapshot(123, "Alliance RP PVP", 10, [Listing(1, 150, 7), Listing(4, 200, 1), Listing(5, 200, 1),
                Listing(6, 100, 0), Listing(7, 10000, 1), Listing(8, 10000, 2), Listing(9, 100, 1)]),
            Snapshot(123, "Alliance RP PVP", 11, [Listing(7, 11500, 3), Listing(8, 11499, 9)]));
        await db.SaveChangesAsync();

        static CommoditySnapshot Snapshot(int id, string name, int hour, List<CommodityObservation> observations) =>
            new() { Region = "eu", HouseId = id, HouseName = name, Ruleset = id == 113 ? 1 : 15,
                DownloadedUtc = May(8, hour), Observations = observations };
    }

    private static BattleNetMedia DashboardMedia(long id, string url, string region = "eu", string locale = "en_GB",
        string mediaType = "item") => new()
    {
        Namespace = $"static-forever-{region}", Locale = locale, MediaType = mediaType, MediaId = id,
        IconUrl = url, DownloadedUtc = May(8)
    };

    [Fact]
    public async Task DashboardAndItemPageReflectCatalogChangesAndExpiryWithRetainedObservations()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, runCleanup: true);
        var now = app.Clock.GetUtcNow().UtcDateTime;
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        AddScreenerSnapshot(db, 1, now, [Listing(42, 100, 1)]);
        AddScreenerSnapshot(db, 2, now.AddMinutes(1), [Listing(43, 100, 1)]);
        await db.SaveChangesAsync();
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);

        const string search = "/?q=dust&region=eu&houseId=123";
        const string details = "/item/42?region=eu&houseId=123";
        var before = await client.GetStringAsync(search);
        Assert.Contains("No items matched", before);
        Assert.Matches(@"<dt>Tracked Items</dt>\s*<dd>2</dd>", before);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(details)).StatusCode);

        var item = CatalogItem(42, "New Dust", 5, 6);
        item.DownloadedUtc = now.AddDays(-30).AddMinutes(90);
        db.BattleNetItems.Add(item);
        await db.SaveChangesAsync();
        var after = await client.GetStringAsync(search);
        Assert.Contains("New Dust", after);
        Assert.Contains("Class 5", after);
        Assert.Contains("Subclass 6", after);
        Assert.Matches(@"<dt>Tracked Items</dt>\s*<dd>2</dd>", after);
        Assert.Contains("New Dust", await client.GetStringAsync(details));

        item.Name = "Renamed Dust";
        item.Quality = "EPIC";
        item.BaseItemLevel = 25;
        item.ClassId = 7;
        item.SubclassId = 9;
        await db.SaveChangesAsync();
        foreach (var url in new[] { search, details })
        {
            var refreshed = await client.GetStringAsync(url);
            Assert.Contains("Renamed Dust", refreshed);
            Assert.DoesNotContain("New Dust", refreshed);
            Assert.Contains("quality-epic", refreshed);
            Assert.Contains("Class 7", refreshed);
            Assert.Contains("Subclass 9", refreshed);
        }
        Assert.Contains("Item level 25", await client.GetStringAsync(details));

        await WaitForCleanupTimerAsync(app.Clock);
        app.Clock.Advance(TimeSpan.FromHours(1));
        await WaitForCleanupTimerAsync(app.Clock);
        client.DefaultRequestHeaders.Remove("Cookie");
        await app.SeedSessionAsync(client);
        Assert.False(await db.BattleNetItems.AnyAsync());
        Assert.Equal(2, await db.CommodityObservations.CountAsync());
        var expired = await client.GetStringAsync(search);
        Assert.Contains("No items matched", expired);
        Assert.Matches(@"<dt>Tracked Items</dt>\s*<dd>2</dd>", expired);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(details)).StatusCode);
    }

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
            Assert.Matches($"""<span class="import-status">\s*Last Import:\s*<time datetime="{instant}">{display}</time>""",
                html);
        }
    }
}
