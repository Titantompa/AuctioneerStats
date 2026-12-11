using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AuctioneerStats.Data;
using AuctioneerStats.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using InMemoryAuctionApp = AutoTest.AuctionPageHttpTests.InMemoryAuctionApp;

namespace AutoTest;

public sealed class ItemDatabaseImportTests
{
    private const string Header = "id,name,item_class,subclass,quality,item_level\n";
    internal const string Catalog = Header + "17,Martin Fury,Armor,Plate,6,5\n";

    [Fact]
    public async Task ImportMapsTheCheckedInSample()
    {
        var csv = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "item_database_sample.csv"));
        var source = new StubCatalog();
        source.Enqueue(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(csv) });
        await using var app = CreateApp(source);

        var result = await app.Services.GetRequiredService<ItemDatabaseImportService>().ImportAsync();
        Assert.Equal(new(ItemDatabaseImportStatus.Imported, 7), result);
        await using var db = await CreateDbAsync(app);
        var catalog = await db.ItemData.OrderBy(item => item.ItemId).ToListAsync();
        Assert.Equal(new (int, string, string, string)[]
        {
            (17, "Martin Fury", "Armor", "Plate"),
            (25, "Worn Shortsword", "Weapon", "One-Handed Sword"),
            (5649, "Tome of Blizzard", "Recipe", "Book"),
            (5650, "Tome of Conjure Water III", "Recipe", "Book"),
            (10424, "Plans: Silvered Bronze Leggings", "Recipe", "Blacksmithing"),
            (286405, "Blooming Heart", "Consumable", "Other"),
            (291874, "Ruined Herb Seeds", "Miscellaneous", "Junk")
        }, catalog.Select(item => (item.ItemId, item.Name, item.Class, item.SubClass)));
        Assert.Equal(new (int, int?)[] { (5, 6), (2, 1), (20, 1), (20, 1), (31, 2), (1, 1), (1, 0) },
            catalog.Select(item => (item.ItemLevel, item.Quality)));
        var import = await db.ImportedItemDatabases.SingleAsync();
        Assert.Equal(catalog.Count, import.NumItems);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(csv)), import.Fingerprint);
        Assert.Null(import.Etag);
        Assert.Equal(DateTimeKind.Utc, import.Timestamp.Kind);
        Assert.Null(Assert.Single(source.Validators));
    }

    [Fact]
    public async Task CatalogImportSavesAllRowsAcrossInsertBatches()
    {
        const int count = 2_001;
        var source = new StubCatalog();
        var rows = Enumerable.Range(1, count).Select(id => $"{id},Smith's Item {id},Armor,Plate,2,15");
        source.Enqueue(Csv(Header + string.Join('\n', rows)));
        await using var app = CreateApp(source);

        var result = await app.Services.GetRequiredService<ItemDatabaseImportService>().ImportAsync();

        Assert.Equal(new(ItemDatabaseImportStatus.Imported, count), result);
        await using var db = await CreateDbAsync(app);
        Assert.Equal(count, await db.ItemData.CountAsync());
        var lastItem = await db.ItemData.SingleAsync(item => item.ItemId == count);
        Assert.Equal(($"Smith's Item {count}", "Armor", "Plate"),
            (lastItem.Name, lastItem.Class, lastItem.SubClass));
    }

    [Fact]
    public async Task ReorderedColumnsAcceptBlankSubclassAndLogBlankClass()
    {
        var source = new StubCatalog();
        source.Enqueue(Csv(""""
            item_level,subclass,ignored,name,id,item_class,quality
            5,Plate,"ignored, value","Fury, ""the Great""",17,Armor,6
            1,,ignored,No Category,18,,
            2,Plate,ignored,"  ",19,Armor,2
            3,Plate,ignored,Invalid ID,not-an-id,Armor,2
            4,Plate,ignored,Missing Column,20
            6,Sword,ignored,Invalid Quality,21,Weapon,unknown
            7,Book,ignored,Missing Quality,22,Recipe
            8,Potion,ignored,Out of Range Quality,23,Consumable,99
            """"));
        var logger = new ImportLogger();
        await using var app = CreateApp(source, logger: logger);

        var result = await app.Services.GetRequiredService<ItemDatabaseImportService>().ImportAsync();
        Assert.Equal(new(ItemDatabaseImportStatus.Imported, 5), result);
        await using var db = await CreateDbAsync(app);
        var catalog = await db.ItemData.OrderBy(item => item.ItemId).ToListAsync();
        Assert.Collection(catalog,
            item => Assert.Equal((17, "Fury, \"the Great\"", "Armor", "Plate", 5, (int?)6),
                (item.ItemId, item.Name, item.Class, item.SubClass, item.ItemLevel, item.Quality)),
            item => Assert.Equal((18, "No Category", "", "", 1, (int?)null),
                (item.ItemId, item.Name, item.Class, item.SubClass, item.ItemLevel, item.Quality)),
            item => Assert.Equal((21, 6, (int?)null), (item.ItemId, item.ItemLevel, item.Quality)),
            item => Assert.Equal((22, 7, (int?)null), (item.ItemId, item.ItemLevel, item.Quality)),
            item => Assert.Equal((23, 8, (int?)null), (item.ItemId, item.ItemLevel, item.Quality)));
        Assert.Equal(5, (await db.ImportedItemDatabases.SingleAsync()).NumItems);
        Assert.Equal((LogLevel.Error, "Item 18 has a blank item_class column."),
            Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error));
    }

    [Theory]
    [InlineData(Header + "17,First,Armor,Plate,6,5\n17,,Armor,Plate,6,5", "repeats item ID 17")]
    [InlineData("name,item_class\nExample,Armor", "Missing required CSV columns: id, subclass, item_level, quality")]
    [InlineData("\n" + Catalog, "Missing required CSV columns: id, name")]
    [InlineData(Header + "17,,Armor,Plate,6,5", "contains no valid items")]
    [InlineData(Catalog + "18,Missing,Armor,Plate,6", "Item 18 has a missing or invalid item_level field")]
    [InlineData(Catalog + "19,Blank,Armor,Plate,6, ", "Item 19 has a missing or invalid item_level field")]
    [InlineData(Catalog + "20,Invalid,Armor,Plate,6,2.5", "Item 20 has a missing or invalid item_level field")]
    public async Task InvalidCatalogPreservesPreviousImport(string csv, string reason)
    {
        var source = new StubCatalog();
        source.Enqueue(Csv(Catalog, "\"first\""));
        source.Enqueue(Csv(csv, "\"second\""));
        await using var app = CreateApp(source);
        var importer = app.Services.GetRequiredService<ItemDatabaseImportService>();
        await importer.ImportAsync();
        await using var scope = app.Services.CreateAsyncScope();
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(scope.ServiceProvider.GetRequiredService<IScanImportService>(),
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), "_Alliance", [(17, 100, 1)]);
        await using var db = await CreateDbAsync(app);
        var saved = await db.ImportedItemDatabases.AsNoTracking().SingleAsync();

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync());
        Assert.Contains(reason, exception.Message);
        await AssertPreservedAsync(db, saved.Fingerprint, saved.Timestamp);
        Assert.Equal(17, (await db.AuctionEntries.SingleAsync()).ItemDataId);
    }

    [Fact]
    public async Task DownloadAndDatabaseFailuresPreservePreviousImport()
    {
        var source = new StubCatalog();
        source.Enqueue(Csv(Catalog, "\"first\""));
        source.Enqueue(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        source.Enqueue(Csv(Catalog.Replace("Martin Fury", "Different Name"), "\"second\""));
        await using var app = CreateApp(source);
        var importer = app.Services.GetRequiredService<ItemDatabaseImportService>();
        await importer.ImportAsync();
        await using var db = await CreateDbAsync(app);
        var saved = await db.ImportedItemDatabases.AsNoTracking().SingleAsync();

        var failure = await Assert.ThrowsAsync<HttpRequestException>(() => importer.ImportAsync());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        await AssertPreservedAsync(db, saved.Fingerprint, saved.Timestamp);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectImport BEFORE INSERT ON ImportedItemDatabases
            BEGIN SELECT RAISE(ABORT, 'synthetic write failure'); END;
            """);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => importer.ImportAsync());
        Assert.IsType<SqliteException>(exception.InnerException);
        await AssertPreservedAsync(db, saved.Fingerprint, saved.Timestamp);
    }

    [Fact]
    public async Task RevalidationUsesCurrentEtagAndWritesOnlyTheRequiredRows()
    {
        const string firstTag = "W/\"one\"";
        const string secondTag = "\"two\"";
        var source = new StubCatalog();
        source.Enqueue(Csv(Catalog, firstTag));
        source.Enqueue(new HttpResponseMessage(HttpStatusCode.NotModified));
        source.Enqueue(Csv(Catalog, secondTag));
        source.Enqueue(Csv(Catalog, secondTag));
        source.Enqueue(Csv(Catalog));
        source.Enqueue(Csv(Catalog.Replace("Martin Fury", "Different Name"), "\"three\""));
        await using var app = CreateApp(source);
        var importer = app.Services.GetRequiredService<ItemDatabaseImportService>();
        await using var db = await CreateDbAsync(app);
        var oldTimestamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.Equal(ItemDatabaseImportStatus.Imported, (await importer.ImportAsync()).Status);
        await db.ImportedItemDatabases.ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Timestamp, oldTimestamp));
        await MarkCatalogAsync(db);
        var first = await db.ImportedItemDatabases.AsNoTracking().SingleAsync();

        Assert.Equal(ItemDatabaseImportStatus.NotModified, (await importer.ImportAsync()).Status);
        var unchanged = await db.ImportedItemDatabases.AsNoTracking().SingleAsync();
        Assert.Equal((first.Fingerprint, first.Etag, oldTimestamp, first.NumItems),
            (unchanged.Fingerprint, unchanged.Etag, unchanged.Timestamp, unchanged.NumItems));
        Assert.Equal("Marker", (await db.ItemData.AsNoTracking().SingleAsync()).Name);

        Assert.Equal(ItemDatabaseImportStatus.ValidatorUpdated, (await importer.ImportAsync()).Status);
        var updated = await db.ImportedItemDatabases.AsNoTracking().SingleAsync();
        Assert.Equal((first.Fingerprint, secondTag, first.NumItems), (updated.Fingerprint, updated.Etag, updated.NumItems));
        Assert.True(updated.Timestamp > oldTimestamp);
        Assert.Equal("Marker", (await db.ItemData.AsNoTracking().SingleAsync()).Name);

        Assert.Equal(ItemDatabaseImportStatus.Imported, (await importer.ImportAsync()).Status);
        Assert.Equal(secondTag, (await db.ImportedItemDatabases.AsNoTracking().SingleAsync()).Etag);
        Assert.Equal("Martin Fury", (await db.ItemData.AsNoTracking().SingleAsync()).Name);

        await MarkCatalogAsync(db);
        Assert.Equal(ItemDatabaseImportStatus.Imported, (await importer.ImportAsync()).Status);
        Assert.Null((await db.ImportedItemDatabases.AsNoTracking().SingleAsync()).Etag);
        Assert.Equal("Martin Fury", (await db.ItemData.AsNoTracking().SingleAsync()).Name);

        Assert.Equal(ItemDatabaseImportStatus.Imported, (await importer.ImportAsync()).Status);
        var replaced = await db.ImportedItemDatabases.AsNoTracking().SingleAsync();
        Assert.NotEqual(first.Fingerprint, replaced.Fingerprint);
        Assert.Equal("\"three\"", replaced.Etag);
        Assert.Equal("Different Name", (await db.ItemData.AsNoTracking().SingleAsync()).Name);
        Assert.Equal(new[] { null, firstTag, firstTag, secondTag, secondTag, null }, source.Validators);
    }

    [Fact]
    public async Task ConcurrentImportsReadTheValidatorAfterEarlierRequestsFinish()
    {
        var source = new StubCatalog();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Enqueue(async cancellationToken =>
        {
            started.SetResult();
            await release.Task.WaitAsync(cancellationToken);
            return Csv(Catalog, "\"first\"");
        });
        source.Enqueue(new HttpResponseMessage(HttpStatusCode.NotModified));
        await using var app = CreateApp(source);
        var importer = app.Services.GetRequiredService<ItemDatabaseImportService>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var first = importer.ImportAsync(timeout.Token);
        await started.Task.WaitAsync(timeout.Token);
        var second = importer.ImportAsync(timeout.Token);
        Assert.Null(Assert.Single(source.Validators));
        release.SetResult();

        Assert.Equal(ItemDatabaseImportStatus.Imported, (await first).Status);
        Assert.Equal(ItemDatabaseImportStatus.NotModified, (await second).Status);
        Assert.Equal(new[] { null, "\"first\"" }, source.Validators);
    }

    [Fact]
    public async Task PrivatePathRequiresConfirmationAndAntiforgery()
    {
        var path = $"/{Guid.NewGuid():N}{Guid.NewGuid():N}";
        var source = new StubCatalog();
        source.Enqueue(Csv(Catalog));
        await using var app = CreateApp(source, path);
        using var client = app.CreateHttpsClient();

        using var missing = await client.GetAsync($"{path}-incorrect");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.DoesNotContain(app.Services.GetRequiredService<EndpointDataSource>().Endpoints,
            endpoint => endpoint is RouteEndpoint route && route.RoutePattern.RawText == path);

        using var confirmation = await client.GetAsync(path);
        confirmation.EnsureSuccessStatusCode();
        Assert.Contains("noindex", confirmation.Headers.GetValues("X-Robots-Tag"));
        var html = await confirmation.Content.ReadAsStringAsync();
        Assert.Contains("Import item catalog", html);
        Assert.Contains("id=\"catalog-import-progress\" class=\"card import-progress\" hidden", html);
        Assert.Contains("<progress aria-labelledby=\"catalog-import-stage\"></progress>", html);
        Assert.Contains("src=\"/js/itemDatabaseImport.js\" defer", html);
        using var script = await client.GetAsync("/js/itemDatabaseImport.js");
        script.EnsureSuccessStatusCode();
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"");
        Assert.True(token.Success);
        Assert.Empty(source.Validators);

        using var unprotected = await client.PostAsync(path, new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, unprotected.StatusCode);
        Assert.Empty(source.Validators);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token.Groups[1].Value)
        });
        using var response = await client.PostAsync(path, form);
        response.EnsureSuccessStatusCode();
        Assert.Contains("Imported 1 catalog item.", await response.Content.ReadAsStringAsync());
        Assert.Single(source.Validators);
        await using var db = await CreateDbAsync(app);
        Assert.Equal(1, (await db.ImportedItemDatabases.SingleAsync()).NumItems);
    }

    [Fact]
    public async Task CatalogReplacementRelinksAuctionsAndControlsItemVisibility()
    {
        var source = new StubCatalog();
        source.Enqueue(Csv(Catalog));
        const string sword = "id,name,item_class,quality,item_level,subclass\n25,Worn Shortsword,Weapon,,2\n";
        source.Enqueue(Csv(sword + "17,Renamed Fury,Weapon,3,7,Mace\n"));
        source.Enqueue(Csv(sword));
        await using var app = CreateApp(source);
        var catalogImporter = app.Services.GetRequiredService<ItemDatabaseImportService>();
        await catalogImporter.ImportAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var scanImporter = scope.ServiceProvider.GetRequiredService<IScanImportService>();
        var lookup = scope.ServiceProvider.GetRequiredService<IItemLookupService>();
        using var scan = new MemoryStream(Encoding.UTF8.GetBytes("""
            AucScanData = { ["Version"] = 1.4, ["scans"] = {
                ["_Alliance"] = { ["ropes"] = {
                    'return {{"|Hitem:17:|h[Scan Fury]|h",15,1,11,nil,1,4,1704240000,"Scan Fury",nil,1,1,true,0,0,0,200,0,false,nil,0,"",17,0,0,0,0,},}',
                    'return {{"|Hitem:25:|h[Scan Sword]|h",15,1,11,nil,1,4,1704240000,"Scan Sword",nil,1,1,true,0,0,0,400,0,false,nil,0,"",25,0,0,0,0,},}'
                } }
            } }
            """));
        await scanImporter.ImportFileAsync(scan, "catalog-scan.lua");
        await using var db = await CreateDbAsync(app);
        using var client = app.CreateHttpsClient();
        var factionId = await db.Factions.Select(faction => faction.Id).SingleAsync();

        var before = await db.AuctionEntries.AsNoTracking().OrderBy(entry => entry.ItemId).ToListAsync();
        Assert.Equal(new int?[] { 17, null }, before.Select(entry => entry.ItemDataId));
        Assert.Empty(await lookup.FindItemsAsync(factionId, "Scan"));
        Assert.Equal("Martin Fury", Assert.Single(await lookup.FindItemsAsync(factionId)).ItemName);
        var dashboard = await client.GetStringAsync("/?search=Fury");
        Assert.Matches("""<dt>Tracked Items</dt>\s*<dd>1</dd>""", dashboard);
        Assert.Matches("""<a class="item-badge item-badge-sm quality-artifact" href="/item/17\?faction=_Alliance"[^>]*>\s*<span class="item-icon" aria-hidden="true"[^>]*></span>""", dashboard);
        var item = await client.GetStringAsync("/item/17?faction=_Alliance");
        Assert.Matches("""<span class="item-badge item-badge-lg quality-artifact"[^>]*>\s*<span class="item-icon" aria-hidden="true"[^>]*></span>""", item);
        Assert.Contains("Item level 5", item);
        Assert.Contains("Item ID 17", item);
        Assert.Contains("Armor · Plate", item);
        Assert.Contains("https://www.wowhead.com/forever/item=17", item);
        using var scanOnly = await client.GetAsync("/item/25");
        Assert.Equal(HttpStatusCode.NotFound, scanOnly.StatusCode);

        await catalogImporter.ImportAsync();
        var renamed = Assert.Single(await lookup.FindItemsAsync(factionId, "Renamed Fury"));
        Assert.Equal(("Weapon", "Mace", (int?)3), (renamed.Class, renamed.SubClass, renamed.Quality));
        item = await client.GetStringAsync("/item/17");
        Assert.Contains("Renamed Fury", item);
        Assert.Contains("Item level 7", item);
        Assert.Contains("quality-rare", item);
        Assert.DoesNotContain("Scan Fury", item);
        dashboard = await client.GetStringAsync("/?search=Shortsword");
        Assert.Matches("""<dt>Tracked Items</dt>\s*<dd>2</dd>""", dashboard);
        Assert.Contains("quality-common", dashboard);
        Assert.Matches("""<small>Weapon\s*</small>""", dashboard);
        item = await client.GetStringAsync("/item/25");
        Assert.Contains("Worn Shortsword", item);
        Assert.Contains("quality-common", item);
        Assert.Contains("Item level 2", item);

        await catalogImporter.ImportAsync();
        var after = await db.AuctionEntries.AsNoTracking().OrderBy(entry => entry.ItemId).ToListAsync();
        Assert.Equal(before.Select(entry => (entry.Id, entry.ItemId, entry.ItemName, entry.BuyoutPrice)),
            after.Select(entry => (entry.Id, entry.ItemId, entry.ItemName, entry.BuyoutPrice)));
        Assert.Equal(new int?[] { null, 25 }, after.Select(entry => entry.ItemDataId));
        Assert.Empty(await lookup.FindItemsAsync(factionId, "Fury"));
        Assert.Equal("Worn Shortsword", Assert.Single(await lookup.FindItemsAsync(factionId)).ItemName);
        using var removed = await client.GetAsync("/item/17");
        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
        dashboard = await client.GetStringAsync("/?search=Fury");
        Assert.Matches("""<dt>Tracked Items</dt>\s*<dd>1</dd>""", dashboard);
        Assert.DoesNotContain("/item/17", dashboard);

        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(scanImporter,
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), "_Alliance", [(25, 300, 1)]);
        item = await client.GetStringAsync("/item/25?faction=_Alliance");
        Assert.Contains("Worn Shortsword", item);
        Assert.Matches("""<p\b[^>]*>Weapon\s*</p>""", item);
        Assert.Contains("Item level 2", item);
        Assert.Contains("quality-common", item);
        Assert.DoesNotContain(">Wool<", item);
        Assert.Equal(2, await db.AuctionEntries.CountAsync(entry => entry.ItemId == 25 && entry.ItemDataId == 25));
    }

    private static async Task AssertPreservedAsync(AppDbContext db, string fingerprint, DateTime timestamp)
    {
        Assert.Equal("Martin Fury", (await db.ItemData.AsNoTracking().SingleAsync()).Name);
        var current = await db.ImportedItemDatabases.AsNoTracking().SingleAsync();
        Assert.Equal((fingerprint, "\"first\"", timestamp, 1),
            (current.Fingerprint, current.Etag, current.Timestamp, current.NumItems));
    }

    private static Task<int> MarkCatalogAsync(AppDbContext db) =>
        db.ItemData.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Name, "Marker"));

    private static InMemoryAuctionApp CreateApp(StubCatalog source, string? path = null, ImportLogger? logger = null) =>
        new(configure: builder =>
        {
            if (path is not null)
            {
                builder.UseSetting("ItemDatabase:ImportPath", path);
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient(nameof(ItemDatabaseImportService)).ConfigurePrimaryHttpMessageHandler(() => source);
                if (logger is not null)
                {
                    services.AddSingleton<ILogger<ItemDatabaseImportService>>(logger);
                }
            });
        });

    private static Task<AppDbContext> CreateDbAsync(InMemoryAuctionApp app) =>
        app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    internal static HttpResponseMessage Csv(string body, string? etag = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/csv")
        };
        response.Headers.ETag = etag is null ? null : EntityTagHeaderValue.Parse(etag);
        return response;
    }

    internal sealed class StubCatalog : HttpMessageHandler
    {
        private readonly ConcurrentQueue<Func<CancellationToken, Task<HttpResponseMessage>>> responses = new();
        public ConcurrentQueue<string?> Validators { get; } = new();

        public void Enqueue(HttpResponseMessage response) => Enqueue(_ => Task.FromResult(response));

        public void Enqueue(Func<CancellationToken, Task<HttpResponseMessage>> response) => responses.Enqueue(response);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://gblaku.github.io/wow-forever-kb/api/items.csv", request.RequestUri?.AbsoluteUri);
            Validators.Enqueue(request.Headers.IfNoneMatch.SingleOrDefault()?.ToString());
            Assert.True(responses.TryDequeue(out var response));
            return response(cancellationToken);
        }
    }

    private sealed class ImportLogger : ILogger<ItemDatabaseImportService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception)));
    }
}
