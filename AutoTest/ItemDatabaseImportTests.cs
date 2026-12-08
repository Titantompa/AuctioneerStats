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
    private const string Catalog = "id,name,item_class,subclass\n17,Martin Fury,Armor,Plate\n";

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
        var rows = Enumerable.Range(1, count).Select(id => $"{id},Smith's Item {id},Armor,Plate");
        source.Enqueue(Csv("id,name,item_class,subclass\n" + string.Join('\n', rows)));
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
    public async Task ReorderedColumnsSkipInvalidRowsAndLogAcceptedBlankCategories()
    {
        var source = new StubCatalog();
        source.Enqueue(Csv(""""
            subclass,ignored,name,id,item_class
            Plate,"ignored, value","Fury, ""the Great""",17,Armor
            ,ignored,No Category,18,
            Plate,ignored,"  ",19,Armor
            Plate,ignored,Invalid ID,not-an-id,Armor
            Plate,ignored,Missing Column,20
            """"));
        var logger = new ImportLogger();
        await using var app = CreateApp(source, logger: logger);

        var result = await app.Services.GetRequiredService<ItemDatabaseImportService>().ImportAsync();
        Assert.Equal(new(ItemDatabaseImportStatus.Imported, 2), result);
        await using var db = await CreateDbAsync(app);
        var catalog = await db.ItemData.OrderBy(item => item.ItemId).ToListAsync();
        Assert.Collection(catalog,
            item => Assert.Equal((17, "Fury, \"the Great\"", "Armor", "Plate"),
                (item.ItemId, item.Name, item.Class, item.SubClass)),
            item => Assert.Equal((18, "No Category", "", ""), (item.ItemId, item.Name, item.Class, item.SubClass)));
        Assert.Equal(2, (await db.ImportedItemDatabases.SingleAsync()).NumItems);
        Assert.Equal(new[]
        {
            (LogLevel.Error, "Item 18 has a blank item_class column."),
            (LogLevel.Error, "Item 18 has a blank subclass column.")
        }, logger.Entries.Where(entry => entry.Level == LogLevel.Error));
    }

    [Theory]
    [InlineData("id,name,item_class,subclass\n17,First,Armor,Plate\n17,,Armor,Plate", "repeats item ID 17")]
    [InlineData("name,item_class\nExample,Armor", "Missing required CSV columns: id, subclass")]
    [InlineData("\nid,name,item_class,subclass\n17,Example,Armor,Plate", "Missing required CSV columns: id, name")]
    [InlineData("id,name,item_class,subclass\n17,,Armor,Plate", "contains no valid items")]
    public async Task InvalidCatalogPreservesPreviousImport(string csv, string reason)
    {
        var source = new StubCatalog();
        source.Enqueue(Csv(Catalog, "\"first\""));
        source.Enqueue(Csv(csv, "\"second\""));
        await using var app = CreateApp(source);
        var importer = app.Services.GetRequiredService<ItemDatabaseImportService>();
        await importer.ImportAsync();
        await using var db = await CreateDbAsync(app);
        var saved = await db.ImportedItemDatabases.AsNoTracking().SingleAsync();

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync());
        Assert.Contains(reason, exception.Message);
        await AssertPreservedAsync(db, saved.Fingerprint, saved.Timestamp);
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
        source.Enqueue(Csv("id,name,item_class,subclass\n25,Worn Shortsword,Weapon,Sword\n"));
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

        var before = await db.AuctionEntries.AsNoTracking().OrderBy(entry => entry.ItemId).ToListAsync();
        Assert.Equal(new int?[] { 17, null }, before.Select(entry => entry.ItemDataId));
        Assert.Empty(await lookup.FindItemsAsync("Scan"));
        Assert.Equal("Martin Fury", Assert.Single(await lookup.FindItemsAsync()).ItemName);

        await catalogImporter.ImportAsync();
        var after = await db.AuctionEntries.AsNoTracking().OrderBy(entry => entry.ItemId).ToListAsync();
        Assert.Equal(before.Select(entry => (entry.Id, entry.ItemId, entry.ItemName, entry.BuyoutPrice)),
            after.Select(entry => (entry.Id, entry.ItemId, entry.ItemName, entry.BuyoutPrice)));
        Assert.Equal(new int?[] { null, 25 }, after.Select(entry => entry.ItemDataId));
        Assert.Empty(await lookup.FindItemsAsync("Fury"));
        Assert.Equal("Worn Shortsword", Assert.Single(await lookup.FindItemsAsync()).ItemName);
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

    private static HttpResponseMessage Csv(string body, string? etag = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/csv")
        };
        response.Headers.ETag = etag is null ? null : EntityTagHeaderValue.Parse(etag);
        return response;
    }

    private sealed class StubCatalog : HttpMessageHandler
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
