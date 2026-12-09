using System.Text;
using System.Text.RegularExpressions;
using AuctioneerStats.Components.Pages;
using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using AuctioneerStats.Services;
using AutoTest.Utils;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoTest;

public sealed class AuctionPageHttpTests
{
    [Fact]
    public async Task EmptyDatabaseShowsZeroMetricsAndUploadControls()
    {
        await using var app = new InMemoryAuctionApp();
        using var client = app.CreateHttpsClient();

        var dashboard = await GetPageAsync(client, "/");
        var upload = await GetPageAsync(client, "/upload");

        Assert.Matches("<dt>Tracked Items</dt>\\s*<dd>0</dd>", dashboard);
        Assert.Matches("<dt>Imported Scans</dt>\\s*<dd>0</dd>", dashboard);
        Assert.Matches("<dt>Factions</dt>\\s*<dd>None</dd>", dashboard);
        Assert.Matches("Last Scan:\\s*Never\\s*</span>", dashboard);
        Assert.Matches("Last Scan:\\s*Never\\s*</span>", upload);
        Assert.Contains("Choose files", dashboard);
        Assert.Contains("Choose files", upload);
        Assert.DoesNotContain("Recent uploads", upload);
        Assert.False(Directory.Exists(app.DataDirectory));
    }

    [Fact]
    public async Task DashboardSearchesCatalogByNameBeforeAnyScan()
    {
        await using var app = new InMemoryAuctionApp();
        using var client = app.CreateHttpsClient();
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            db.ItemData.AddRange(
                new ItemData { ItemId = 100, Name = "Wool Cloth", Class = "Trade Goods", SubClass = "Cloth" },
                new ItemData { ItemId = 101, Name = "Silk Cloth", Class = "Trade Goods", SubClass = "Cloth" },
                new ItemData { ItemId = 102, Name = "Wool Dye", Class = "Trade Goods", SubClass = "Other" },
                new ItemData { ItemId = 103, Name = "Wool Tonic", Class = "Consumable", SubClass = "Other" });
            await db.SaveChangesAsync();
        }

        var dashboard = await GetPageAsync(client, "/");
        Assert.DoesNotContain("Apply filters", dashboard);
        Assert.DoesNotContain("name=\"category\"", dashboard);
        Assert.DoesNotContain("name=\"subclass\"", dashboard);
        Assert.Contains("Enter an item name to see results.", dashboard);
        Assert.DoesNotContain("screener-table", dashboard);

        var blankSearch = await GetPageAsync(client, "/?search=+%20&category=Trade+Goods&subclass=Cloth&sort=supply");
        Assert.Contains("Enter an item name to see results.", blankSearch);
        Assert.DoesNotContain("screener-table", blankSearch);

        var filtered = await GetPageAsync(client, "/?search=wOoL&category=Trade+Goods&subclass=Cloth");
        Assert.Contains("Wool Cloth", filtered);
        Assert.Contains("Wool Dye", filtered);
        Assert.Contains("Wool Tonic", filtered);
        Assert.DoesNotContain("Silk Cloth", filtered);
        Assert.Contains("value=\"wOoL\"", filtered);
        var noMatches = await GetPageAsync(client, "/?search=missing");
        Assert.Contains("No items match the active filters.", noMatches);
    }

    [Fact]
    public async Task ImportedScansAppearInDashboardMetricsAndUploadHistory()
    {
        await using var app = new InMemoryAuctionApp();
        using var client = app.CreateHttpsClient();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>()
                .CreateDbContextAsync();
            db.ItemData.AddRange(
                new ItemData { ItemId = 100, Name = "Wool Cloth", Class = "Trade Goods", SubClass = "Cloth" },
                new ItemData { ItemId = 101, Name = "Linen Cloth", Class = "Trade Goods", SubClass = "Cloth" });
            await db.SaveChangesAsync();
            var importer = scope.ServiceProvider.GetRequiredService<IScanImportService>();
            using var newer = ScanStream("""
                AucScanData = { ["Version"] = 1.4, ["scans"] = {
                    ["_Alliance"] = { ["ropes"] = {
                        'return {{"|Hitem:100:|h[Wool]|h",15,1,11,nil,1,4,1704240000,"Wool",nil,1,1,true,0,0,0,200,0,false,nil,0,"",100,0,0,0,0,},}',
                        'return {{"|Hitem:102:|h[Silk]|h",15,1,11,nil,1,4,1704326400,"Silk",nil,1,1,true,0,0,0,0,0,false,nil,0,"",102,0,0,0,0,},}'
                    } }
                } }
                """);
            using var older = ScanStream("""
                AucScanData = { ["Version"] = 1.4, ["scans"] = {
                    ["_Horde"] = { ["ropes"] = {
                        'return {{"|Hitem:100:|h[Wool]|h",15,1,11,nil,1,4,1704153600,"Wool",nil,2,1,true,0,0,0,300,0,false,nil,0,"",100,0,0,0,0,},}',
                        'return {{"|Hitem:101:|h[Linen]|h",15,1,11,nil,1,4,1704153600,"Linen",nil,1,1,true,0,0,0,400,0,false,nil,0,"",101,0,0,0,0,},}'
                    } }
                } }
                """);
            using var invalid = ScanStream("""AucScanData = { ["Version"] = 2.5, ["scans"] = {} }""");

            await importer.ImportFileAsync(newer, "newer.lua");
            await importer.ImportFileAsync(older, "older.lua");
            await Assert.ThrowsAsync<UnsupportedScanVersionException>(() => importer.ImportFileAsync(invalid, "invalid.lua"));
        }

        var dashboard = await GetPageAsync(client, "/");
        var upload = await GetPageAsync(client, "/upload");
        var hordeWithoutItemFilters = await GetPageAsync(client, "/?faction=_Horde&sort=supply");
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            Assert.False(await db.ScreenerSlotStatCaches.AnyAsync());
        }

        var alliance = await GetPageAsync(client, "/?search=cloth");
        var hordeBySpread = await GetPageAsync(client, "/?search=cloth&faction=_Horde&sort=spread");
        var hordeBySupply = await GetPageAsync(client, "/?search=cloth&faction=_Horde&sort=supply");
        const string latestScan = """Last Scan:\s*<time datetime="2024-01-03T00:00:00\.0000000Z">2024-01-03 00:00 UTC</time>""";

        Assert.Matches("<dt>Tracked Items</dt>\\s*<dd>2</dd>", dashboard);
        Assert.Matches("<dt>Imported Scans</dt>\\s*<dd>3</dd>", dashboard);
        Assert.Matches("<dt>Factions</dt>\\s*<dd>Alliance, Horde</dd>", dashboard);
        Assert.Matches(latestScan, dashboard);
        Assert.Matches(latestScan, upload);
        Assert.Contains("Choose files", dashboard);
        Assert.Contains("Enter an item name to see results.", hordeWithoutItemFilters);
        Assert.DoesNotContain("screener-table", hordeWithoutItemFilters);
        Assert.Contains("value=\"_Horde\" selected", hordeWithoutItemFilters);
        Assert.Contains("/item/100?faction=_Alliance", alliance);
        Assert.Contains("value=\"_Horde\" selected", hordeBySupply);
        Assert.Contains("value=\"supply\" selected", hordeBySupply);
        Assert.Matches("/item/101\\?faction=_Horde.*?/item/100\\?faction=_Horde", hordeBySpread);
        Assert.Matches("/item/100\\?faction=_Horde.*?/item/101\\?faction=_Horde", hordeBySupply);
        Assert.Contains("Recent uploads", upload);
        Assert.Contains("newer.lua", upload);
        Assert.Contains("older.lua", upload);
        Assert.Contains("invalid.lua", upload);
        Assert.False(Directory.Exists(app.DataDirectory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItemPageDisplaysLiquidityDepthForTheSelectedFaction(bool useSingleLevel)
    {
        await using var app = new InMemoryAuctionApp(configure: useSingleLevel
            ? builder => builder.UseSetting("LiquidityDepth:MaxLevels", "1")
            : null);
        using var client = app.CreateHttpsClient();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>()
                .CreateDbContextAsync();
            db.ItemData.AddRange(
                new ItemData { ItemId = 100, Name = "Wool Cloth", Class = "Trade Goods", SubClass = "Cloth" },
                new ItemData { ItemId = 101, Name = "Linen Cloth", Class = "Trade Goods", SubClass = "Cloth" });
            await db.SaveChangesAsync();
            var importer = scope.ServiceProvider.GetRequiredService<IScanImportService>();
            var scanTime = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
            await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, scanTime, "_Alliance",
                [(100, 10, 1), (100, 20, 2), (100, 40, 2)]);
            await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, scanTime.AddDays(1), "_Horde",
                [(100, 4, 3)]);
        }

        var alliance = await GetPageAsync(client, "/item/100?faction=_Alliance");
        var table = Regex.Match(alliance, """<table class="depth-table.*?</table>""", RegexOptions.Singleline).Value;
        Assert.DoesNotContain("Cumulative supply", table);
        var rows = Regex.Matches(table, """<tr[^>]*>\s*<th scope="row".*?</tr>""", RegexOptions.Singleline);
        if (useSingleLevel)
        {
            var row = Assert.Single(rows);
            Assert.Matches("""(?s)10c</span>.*?20c</span>.*?<td[^>]*>3</td>""", row.Value);
            AssertDepthVolume(row, units: 5, cumulativeUnits: 5, percent: 100, cost: 70);
        }
        else
        {
            Assert.Equal(2, rows.Count);
            Assert.Matches("""(?s)10c</span>.*?<td[^>]*>2</td>""", rows[0].Value);
            AssertDepthVolume(rows[0], units: 3, cumulativeUnits: 3, percent: 60, cost: 30);
            Assert.Matches("""(?s)20c</span>.*?<td[^>]*>1</td>""", rows[1].Value);
            AssertDepthVolume(rows[1], units: 2, cumulativeUnits: 5, percent: 40, cost: 70);
        }

        var horde = await GetPageAsync(client, "/item/100?faction=_Horde");
        Assert.Matches("""(?s)<th scope="row"[^>]*>\s*<span[^>]*>\s*<span class="currency-copper">2c</span>.*?width: 100%.*?4c</span>""", horde);
        var catalogOnly = await GetPageAsync(client, "/item/101");
        Assert.Contains("No listings are available for liquidity depth in the selected faction.", catalogOnly);
        Assert.DoesNotContain("depth-table", catalogOnly);
    }

    [Fact]
    public async Task ItemHistoryUsesTheLatestEligibleSnapshotAndShowsIndependentFreshness()
    {
        var now = new DateTime(2025, 1, 13, 23, 30, 0, DateTimeKind.Utc);
        await using var app = new InMemoryAuctionApp(configure: builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedTimeProvider(now))));
        using var client = app.CreateHttpsClient();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await using var db = await services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        db.ItemData.AddRange(
            new ItemData { ItemId = 100, Name = "Wool Cloth", Class = "Trade Goods", SubClass = "Cloth" },
            new ItemData { ItemId = 101, Name = "Linen Cloth", Class = "Trade Goods", SubClass = "Cloth" },
            new ItemData { ItemId = 102, Name = "Silk Cloth", Class = "Trade Goods", SubClass = "Cloth" });
        await db.SaveChangesAsync();
        var importer = services.GetRequiredService<IScanImportService>();
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, now.AddDays(-4), "_Alliance", [(101, 5, 1)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, now.AddDays(-3), "_Alliance", [(100, 10, 1)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, now, "_Alliance", [(103, 1, 1)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, now.AddDays(1), "_Alliance", [(101, 5, 1)]);

        var recent = await GetPageAsync(client, "/item/100?faction=_Alliance");
        Assert.Contains("Timezone: UTC (fallback)", recent);
        Assert.Matches("""<option value="ThirtyDays"[^>]*\bselected>30d</option>""", recent);
        Assert.Matches("""<option value="AllDays"[^>]*\bselected>All Days</option>""", recent);
        Assert.DoesNotContain("item-freshness-warning", recent);
        var stale = await GetPageAsync(client, "/item/101?faction=_Alliance");
        Assert.Contains("This item has not been seen in a scan in the last three days.", stale);
        var never = await GetPageAsync(client, "/item/102?faction=_Alliance");
        Assert.Contains("This item has never been seen in a scan.", never);
        Assert.DoesNotContain("value=\"_Alliance\"", never);
        Assert.Contains("No successful scans were observed for this view.", never);

        var analytics = services.GetRequiredService<IArbitrageAnalyticsService>();
        var factionId = await db.Factions.Where(faction => faction.Name == "_Alliance").Select(faction => faction.Id)
            .SingleAsync();
        var history = await analytics.GetItemSnapshotHistoryAsync(factionId, 100, now);
        Assert.NotNull(history);
        Assert.Equal(now.AddDays(-3), history.LatestUtc);
        var hours = await LocalAuctionHistory.LoadAsync(analytics, factionId, 100, history,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"), HistoryLookback.ThirtyDays, HistoryDayMode.AllDays);
        var slots = hours.SelectMany(hour => hour.Slots).ToArray();
        Assert.Equal(720, slots.Length);
        Assert.Equal(new DateOnly(2024, 12, 13), slots.Min(slot => slot.LocalDate));
        Assert.Equal(new DateOnly(2025, 1, 11), slots.Max(slot => slot.LocalDate));
        Assert.Single(slots, slot => slot.Statistics is not null);
    }

    [Fact]
    public async Task ItemChartDistinguishesZeroSupplyAndMissingHoursAndSelectsOnlyListedFactions()
    {
        await using var app = new InMemoryAuctionApp();
        using var client = app.CreateHttpsClient();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await using var db = await services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        db.ItemData.AddRange(
            new ItemData { ItemId = 100, Name = "Wool Cloth" },
            new ItemData { ItemId = 101, Name = "Linen Cloth" });
        await db.SaveChangesAsync();
        var importer = services.GetRequiredService<IScanImportService>();
        var time = new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, time, "_Alliance",
            [(100, 100, 1), (100, 500_000, 1)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, time.AddHours(-1), "_Alliance", [(101, 100, 0)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, time, "_Horde", [(200, 200, 1)]);

        var html = await GetPageAsync(client, "/item/100?faction=_Horde");
        Assert.Contains("value=\"_Alliance\"", html);
        Assert.DoesNotContain("value=\"_Horde\"", html);
        Assert.Contains("Smoothed P50 (median)", html);
        Assert.Contains("Average listed units per snapshot", html);
        Assert.Contains("07:00, 0 average listed units", html);
        Assert.Contains("08:00, 2 average listed units", html);
        Assert.Contains("09:00, no successful scan", html);
        Assert.Contains("Listings above the price axis are included in hourly totals.", html);
        Assert.Matches("""<circle[^>]* cy="127"[^>]* class="price-dot p50"[^>]*>""", html);
        Assert.Contains("depth-table", html);

        var zero = await GetPageAsync(client, "/item/101");
        Assert.Contains("Successful scans observed zero listed units for this item in this view.", zero);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static void AssertDepthVolume(Match row, int units, int cumulativeUnits, int percent, int cost)
    {
        Assert.Matches($$"""(?s)<td[^>]*>\s*<span class="depth-units"[^>]*>.*?aria-label="{{percent}}% of total volume".*?width: {{percent}}%.*?<span[^>]*>{{units}}</span>\s*</span>\s*</td>\s*<td[^>]*>{{cumulativeUnits}}</td>.*?{{cost}}c</span>""",
            row.Value);
    }

    private static MemoryStream ScanStream(string lua) => new(Encoding.UTF8.GetBytes(lua));

    private static async Task<string> GetPageAsync(HttpClient client, string route)
    {
        using var response = await client.GetAsync(route);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET {route} returned {(int)response.StatusCode}.\n{html}");
        return Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
    }

    internal sealed class InMemoryAuctionApp(IInterceptor? interceptor = null, Action<IWebHostBuilder>? configure = null)
        : WebApplicationFactory<Program>
    {
        // Keep the shared database alive while startup, imports, and requests use their own connections.
        private readonly SqliteConnection keeper = new(new SqliteConnectionStringBuilder
        {
            DataSource = $"auctionstats-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            Pooling = false,
            ForeignKeys = true
        }.ToString());

        public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), $"auctionstats-{Guid.NewGuid():N}");

        public HttpClient CreateHttpsClient() => CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            keeper.Open();
            builder.UseSetting("Storage:DataDirectory", DataDirectory);
            builder.UseSetting("Logging:EventLog:LogLevel:Default", "None");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContextFactory<AppDbContext>(options =>
                {
                    options.UseSqlite(keeper.ConnectionString);
                    if (interceptor is not null)
                    {
                        options.AddInterceptors(interceptor);
                    }
                });
                services.PostConfigure<KeyManagementOptions>(options => options.XmlRepository = new InMemoryKeyRepository());
            });
            configure?.Invoke(builder);
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                await base.DisposeAsync();
            }
            finally
            {
                await keeper.DisposeAsync();
            }
        }
    }
}
