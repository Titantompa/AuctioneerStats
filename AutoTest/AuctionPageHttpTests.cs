using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AuctioneerStats.Data;
using AuctioneerStats.Services;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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
    public async Task ImportedScansAppearInDashboardMetricsAndUploadHistory()
    {
        await using var app = new InMemoryAuctionApp();
        using var client = app.CreateHttpsClient();
        await using (var scope = app.Services.CreateAsyncScope())
        {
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
                        'return {{"|Hitem:100:|h[Wool]|h",15,1,11,nil,1,4,1704153600,"Wool",nil,1,1,true,0,0,0,300,0,false,nil,0,"",100,0,0,0,0,},}',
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
        const string latestScan = """Last Scan:\s*<time datetime="2024-01-03T00:00:00\.0000000Z">2024-01-03 00:00 UTC</time>""";

        Assert.Matches("<dt>Tracked Items</dt>\\s*<dd>2</dd>", dashboard);
        Assert.Matches("<dt>Imported Scans</dt>\\s*<dd>3</dd>", dashboard);
        Assert.Matches("<dt>Factions</dt>\\s*<dd>Alliance, Horde</dd>", dashboard);
        Assert.Matches(latestScan, dashboard);
        Assert.Matches(latestScan, upload);
        Assert.Contains("Choose files", dashboard);
        Assert.Contains("Recent uploads", upload);
        Assert.Contains("newer.lua", upload);
        Assert.Contains("older.lua", upload);
        Assert.Contains("invalid.lua", upload);
        Assert.False(Directory.Exists(app.DataDirectory));
    }

    private static MemoryStream ScanStream(string lua) => new(Encoding.UTF8.GetBytes(lua));

    private static async Task<string> GetPageAsync(HttpClient client, string route)
    {
        using var response = await client.GetAsync(route);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET {route} returned {(int)response.StatusCode}.\n{html}");
        return Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
    }

    private sealed class InMemoryAuctionApp : WebApplicationFactory<Program>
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
                services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(keeper.ConnectionString));
                services.PostConfigure<KeyManagementOptions>(options => options.XmlRepository = new InMemoryKeyRepository());
            });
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

    private sealed class InMemoryKeyRepository : IXmlRepository
    {
        private readonly ConcurrentQueue<XElement> elements = new();

        public IReadOnlyCollection<XElement> GetAllElements() => elements.Select(element => new XElement(element)).ToArray();

        public void StoreElement(XElement element, string friendlyName) => elements.Enqueue(new XElement(element));
    }
}
