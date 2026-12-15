using System.Net;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static AutoTest.StatisticsCacheTestRows;

namespace AutoTest;

public sealed class StartupHttpTests : IDisposable
{
    private const string BaselineMigration = "20261211130446_InitialBaseline";
    private const string AuctionImportHistoryMigration = "20261211203148_AddAuctionImportHistory";
    private const string MediaReferencesMigration = "20261212062249_AddBattleNetMediaReferences";
    private const string SharedMediaMigration = "20261212063022_UseSharedBattleNetMedia";
    private const string CraftingCatalogMigration = "20261214140952_AddBattleNetCraftingCatalog";
    private readonly DirectoryInfo _storage = Directory.CreateTempSubdirectory("wowahstats-tests-");

    private string DatabasePath => Path.Combine(_storage.FullName, "wowahstats.db");

    [Theory]
    [InlineData(null)]
    [InlineData(BaselineMigration)]
    [InlineData(AuctionImportHistoryMigration)]
    [InlineData(MediaReferencesMigration)]
    [InlineData(SharedMediaMigration)]
    [InlineData(CraftingCatalogMigration)]
    public async Task DashboardStartsWithCurrentSchemaInWalMode(string? startingMigration)
    {
        var savedUtc = DateTime.UtcNow;
        var hasSavedAuction = startingMigration is AuctionImportHistoryMigration or SharedMediaMigration or CraftingCatalogMigration;
        var hasSavedRecipes = startingMigration == CraftingCatalogMigration;
        if (startingMigration is not null)
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                ForeignKeys = true,
                Pooling = false
            }.ToString();
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
            await using var baselineContext = new AppDbContext(options);
            await baselineContext.Database.MigrateAsync(startingMigration);
            if (startingMigration == MediaReferencesMigration)
            {
                await baselineContext.Database.ExecuteSqlRawAsync("""
                    INSERT INTO BattleNetItemIcons (Namespace, Locale, ItemId, MediaId, IconUrl, DownloadedUtc)
                    VALUES ('static-forever-eu', 'en_GB', 1, 100, 'https://example.test/older.jpg', '2026-12-10 01:00:00'),
                           ('static-forever-eu', 'en_GB', 2, 100, 'https://example.test/newer.jpg', '2026-12-10 02:00:00'),
                           ('static-forever-eu', 'en_GB', 3, 100, NULL, '2026-12-10 03:00:00'),
                           ('static-forever-eu', 'en_GB', 4, NULL, 'https://example.test/unverified.jpg', '2026-12-10 04:00:00');
                    """);
            }

            if (hasSavedAuction)
            {
                if (startingMigration == CraftingCatalogMigration)
                    await baselineContext.Database.ExecuteSqlRawAsync("INSERT INTO AuctionHouses (Region, HouseId) VALUES ('eu', 123);");
                await baselineContext.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO CommoditySnapshots (Id, Region, Ruleset, HouseId, HouseName, DownloadedUtc)
                    VALUES (42, 'eu', 15, 123, 'Alliance RP PVP', {savedUtc});
                    INSERT INTO CommodityObservations (SnapshotId, ItemId, UnitPriceCopper, Quantity)
                    VALUES (42, 765, 100, 10);
                    """);
            }

            if (startingMigration == SharedMediaMigration)
            {
                await baselineContext.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO AuctionImportCycles (Id, StartedUtc, Status) VALUES (10, {savedUtc}, 1);
                    INSERT INTO AuctionHouseImports (CycleId, Region, Ruleset, HouseId, HouseName, Status, ElapsedMilliseconds)
                    VALUES (10, 'eu', 15, 123, 'Alliance RP PVP', 0, 100);
                    INSERT INTO BattleNetItems (Namespace, Locale, ItemId, Name, ClassId, SubclassId, Quality, BaseItemLevel, DownloadedUtc, MediaId)
                    VALUES ('static-forever-eu', 'en_GB', 765, 'Silverleaf', 7, 9, 'COMMON', 1, {savedUtc}, 101);
                    INSERT INTO BattleNetMedia (Namespace, Locale, MediaType, MediaId, IconUrl, DownloadedUtc)
                    VALUES ('static-forever-eu', 'en_GB', 'item', 101, 'https://example.test/silverleaf.jpg', {savedUtc});
                    """);
            }

            if (hasSavedRecipes)
            {
                await baselineContext.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO BattleNetItems (Namespace, Locale, ItemId, Name, ClassId, SubclassId, Quality, BaseItemLevel, DownloadedUtc)
                    VALUES ('static-forever-us', 'en_GB', 7, 'Input', 7, 9, 'COMMON', 1, {savedUtc}),
                           ('static-forever-us', 'en_GB', 8, 'Output', 7, 9, 'COMMON', 1, {savedUtc}),
                           ('static-forever-eu', 'en_GB', 7, 'Input', 7, 9, 'COMMON', 1, {savedUtc});
                    INSERT INTO BattleNetRecipes (Namespace, Locale, RecipeId, Name, DownloadedUtc)
                    VALUES ('static-forever-eu', 'en_GB', 100, 'Zero ingredient', {savedUtc}),
                           ('static-forever-eu', 'en_GB', 101, 'Zero output range bound', {savedUtc}),
                           ('static-forever-eu', 'en_GB', 102, 'No ingredients', {savedUtc}),
                           ('static-forever-eu', 'en_GB', 103, 'Unknown regional output', {savedUtc}),
                           ('static-forever-us', 'en_GB', 100, 'Valid recipe', {savedUtc});
                    INSERT INTO BattleNetRecipeItems (Namespace, Locale, RecipeId, Position, ItemId, Kind, Quantity, MinimumQuantity, MaximumQuantity)
                    VALUES ('static-forever-eu', 'en_GB', 100, 0, 7, 0, '0.0', NULL, NULL),
                           ('static-forever-eu', 'en_GB', 100, 1, 8, 1, '1.0', NULL, NULL),
                           ('static-forever-eu', 'en_GB', 101, 0, 7, 0, '1.0', NULL, NULL),
                           ('static-forever-eu', 'en_GB', 101, 1, 9, 1, NULL, '0.0', '2.0'),
                           ('static-forever-eu', 'en_GB', 102, 0, 9, 1, '1.0', NULL, NULL),
                           ('static-forever-eu', 'en_GB', 103, 0, 7, 0, '1.0', NULL, NULL),
                           ('static-forever-eu', 'en_GB', 103, 1, 8, 1, '1.0', NULL, NULL),
                           ('static-forever-us', 'en_GB', 100, 0, 7, 0, '1.0', NULL, NULL),
                           ('static-forever-us', 'en_GB', 100, 1, 8, 1, '1.0', NULL, NULL);
                    INSERT INTO BattleNetSkillTiers (Namespace, Locale, ProfessionId, SkillTierId, Name, DownloadedUtc)
                    VALUES ('static-forever-eu', 'en_GB', 1, 11, 'Smithing', {savedUtc}),
                           ('static-forever-us', 'en_GB', 1, 11, 'Smithing', {savedUtc});
                    INSERT INTO BattleNetSkillTierRecipes (Namespace, Locale, ProfessionId, SkillTierId, RecipeId)
                    VALUES ('static-forever-eu', 'en_GB', 1, 11, 100),
                           ('static-forever-eu', 'en_GB', 1, 11, 101),
                           ('static-forever-eu', 'en_GB', 1, 11, 102),
                           ('static-forever-eu', 'en_GB', 1, 11, 103),
                           ('static-forever-us', 'en_GB', 1, 11, 100);
                    """);
            }
        }

        var keysInMemory = new InMemoryKeyRepository();
        await using var app = new TestWebApp(_storage.FullName, keysInMemory);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var context = await factory.CreateDbContextAsync();
        context.BattleNetUsers.Add(new BattleNetUser("another-registered-user"));
        await context.SaveChangesAsync();

        var dashboard = await client.GetStringAsync("/");

        var savedSnapshotCount = hasSavedAuction ? 1 : 0;
        Assert.Matches($@"<dt>Tracked Items</dt>\s*<dd>{savedSnapshotCount}</dd>", dashboard);
        Assert.Matches($@"<dt>Tracked Recipes</dt>\s*<dd>{(hasSavedRecipes ? 1 : 0)}</dd>", dashboard);
        Assert.Matches($@"<dt>Imported Snapshots</dt>\s*<dd>{savedSnapshotCount}</dd>", dashboard);
        Assert.Matches(@"<dt>Users</dt>\s*<dd>2</dd>", dashboard);
        Assert.DoesNotContain("href=\"/upload\"", dashboard);
        var keys = new DirectoryInfo(Path.Combine(_storage.FullName, "keys"));
        Assert.True(keys.Exists);
        Assert.Empty(keys.EnumerateFiles());

        using var upload = await client.GetAsync("/upload");
        Assert.Equal(HttpStatusCode.NotFound, upload.StatusCode);
        Assert.DoesNotContain("href=\"/upload\"", await upload.Content.ReadAsStringAsync());
        Assert.DoesNotContain("href=\"/upload\"", await client.GetStringAsync("/Error"));

        var css = await client.GetStringAsync("/css/app.css");
        Assert.Contains("color-scheme: dark", css);

        Assert.Collection(await context.Database.GetAppliedMigrationsAsync(),
            migration => Assert.Equal(BaselineMigration, migration),
            migration => Assert.EndsWith("_AddBattleNetUser", migration),
            migration => Assert.EndsWith("_AddAuditEvent", migration),
            migration => Assert.EndsWith("_AddBattleNetUserDomains", migration),
            migration => Assert.EndsWith("_AddAuctionSnapshots", migration),
            migration => Assert.Equal(AuctionImportHistoryMigration, migration),
            migration => Assert.EndsWith("_AddBattleNetItemCatalog", migration),
            migration => Assert.Equal(MediaReferencesMigration, migration),
            migration => Assert.Equal(SharedMediaMigration, migration),
            migration => Assert.EndsWith("_AddAuctionStatisticsCaches", migration),
            migration => Assert.EndsWith("_AddBattleNetItemClasses", migration),
            migration => Assert.Equal(CraftingCatalogMigration, migration),
            migration => Assert.EndsWith("_RemoveInvalidCraftingRecipes", migration),
            migration => Assert.EndsWith("_AddMedianHourlyP5", migration),
            migration => Assert.EndsWith("_RemoveRecipesWithUnknownItems", migration),
            migration => Assert.EndsWith("_AddRecipeProfitAndVendorPrices", migration));
        if (hasSavedRecipes)
        {
            var recipe = await context.BattleNetRecipes.Include(row => row.Items).SingleAsync();
            Assert.Equal(("static-forever-us", 100), (recipe.Namespace, recipe.RecipeId));
            Assert.Equal(1m, Assert.Single(recipe.Items, row => row.Kind == BattleNetRecipeItemKind.Ingredient).Quantity);
            Assert.Equal(1m, Assert.Single(recipe.Items, row => row.Kind == BattleNetRecipeItemKind.Output).Quantity);
            Assert.Equal(2, await context.BattleNetRecipeItems.CountAsync());
            var memberships = await context.BattleNetSkillTierRecipes.Where(row => row.Namespace == "static-forever-eu")
                .OrderBy(row => row.RecipeId)
                .Select(row => row.RecipeId).ToArrayAsync();
            Assert.Equal([100, 101, 102, 103], memberships);
            Assert.All(await context.BattleNetItems.ToListAsync(), item => Assert.Null(item.PricingCheckedUtc));
        }
        if (startingMigration == MediaReferencesMigration)
        {
            var media = await context.BattleNetMedia.SingleAsync();
            Assert.Equal(("static-forever-eu", "en_GB", "item", 100L), (media.Namespace, media.Locale, media.MediaType, media.MediaId));
            Assert.Equal("https://example.test/newer.jpg", media.IconUrl);
            Assert.Equal(new DateTime(2026, 12, 10, 2, 0, 0, DateTimeKind.Utc), media.DownloadedUtc);
        }
        if (hasSavedAuction)
        {
            var house = await context.AuctionHouses.SingleAsync();
            Assert.Equal(("eu", 123), (house.Region, house.HouseId));
            var snapshot = await context.CommoditySnapshots.SingleAsync();
            Assert.Equal((42L, savedUtc), (snapshot.Id, snapshot.DownloadedUtc));
            var observation = await context.CommodityObservations.SingleAsync();
            Assert.Equal((42L, 765, 100L, 10L), (observation.SnapshotId, observation.ItemId, observation.UnitPriceCopper, observation.Quantity));
        }

        Assert.False(await context.ItemTimeSlotStatCache.AnyAsync());
        Assert.False(await context.ScreenerSlotStatCache.AnyAsync());
        Assert.False(await context.RecipeProfitCache.AnyAsync());
        if (startingMigration == SharedMediaMigration)
        {
            var cycle = await context.AuctionImportCycles.Include(entry => entry.Houses).SingleAsync();
            Assert.Equal((10L, savedUtc, AuctionImportCycleStatus.Completed), (cycle.Id, cycle.StartedUtc, cycle.Status));
            Assert.Equal(123, Assert.Single(cycle.Houses).HouseId);
            var item = await context.BattleNetItems.SingleAsync();
            Assert.Equal((765, "Silverleaf", 101L), (item.ItemId, item.Name, item.MediaId));
            Assert.Equal("https://example.test/silverleaf.jpg", (await context.BattleNetMedia.SingleAsync()).IconUrl);

            context.ItemTimeSlotStatCache.Add(ItemSlot(savedUtc.AddHours(-1), savedUtc, itemId: 765));
            context.ScreenerSlotStatCache.Add(ScreenerSlot(savedUtc.AddHours(-1), savedUtc, itemId: 765, spread: 19.875m));
            await context.SaveChangesAsync();
        }

        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", await command.ExecuteScalarAsync());
        command.CommandText = "PRAGMA foreign_keys;";
        Assert.Equal(1L, await command.ExecuteScalarAsync());
        command.CommandText = """
            SELECT name FROM sqlite_schema
            WHERE type = 'table' AND name NOT GLOB 'sqlite_*' AND name NOT GLOB '__EF*'
            ORDER BY name;
            """;
        await using (var tables = await command.ExecuteReaderAsync())
        {
            var names = new List<string>();
            while (await tables.ReadAsync())
            {
                names.Add(tables.GetString(0));
            }

            Assert.Equal(["AuctionHouseImports", "AuctionHouseIndexEntry", "AuctionHouseIndexes", "AuctionHouses", "AuctionImportCycles", "AuditEvent",
                "BattleNetCraftingRetries", "BattleNetDiscoveredSkillTier", "BattleNetItemClasses", "BattleNetItemSubclasses",
                "BattleNetItems", "BattleNetMedia", "BattleNetProfessionIndexes", "BattleNetProfessions", "BattleNetRecipeItems",
                "BattleNetRecipes", "BattleNetSkillTierRecipes", "BattleNetSkillTiers", "BattleNetUser",
                "BattleNetUserDomains", "CommodityObservations", "CommoditySnapshots",
                "ItemTimeSlotStatCache", "RecipeProfitCache", "RecipeProfitInterval", "RecipeProfitItem",
                "ScreenerSlotStatCache"], names);
        }

        await using var restartedApp = new TestWebApp(_storage.FullName, keysInMemory);
        using var restartedClient = restartedApp.CreateHttpsClient();
        restartedClient.DefaultRequestHeaders.Add("Cookie", client.DefaultRequestHeaders.GetValues("Cookie"));
        using var staleSession = await restartedClient.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, staleSession.StatusCode);
        Assert.Equal("/sign-in", staleSession.Headers.Location?.OriginalString);

        restartedClient.DefaultRequestHeaders.Remove("Cookie");
        await restartedApp.SeedSessionAsync(restartedClient);
        Assert.Matches($@"<dt>Imported Snapshots</dt>\s*<dd>{savedSnapshotCount}</dd>",
            await restartedClient.GetStringAsync("/"));
        if (startingMigration == SharedMediaMigration)
        {
            var restartedFactory = restartedApp.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var restartedContext = await restartedFactory.CreateDbContextAsync();
            var itemSlot = await restartedContext.ItemTimeSlotStatCache.SingleAsync();
            var screenerSlot = await restartedContext.ScreenerSlotStatCache.SingleAsync();
            Assert.Equal((765, savedUtc, 110L), (itemSlot.ItemId, itemSlot.EndUtc, itemSlot.P5UnitPriceCopper));
            Assert.Equal((765, savedUtc, 19.875m), (screenerSlot.ItemId, screenerSlot.EndUtc, screenerSlot.SpreadPercentage));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartupRejectsUnsupportedDatabaseAndKeepsItsContents(bool hasUnknownMigration)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Pooling = false
        }.ToString();
        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE ExistingData (Value TEXT); INSERT INTO ExistingData VALUES ('keep me');";
            await command.ExecuteNonQueryAsync();

            if (hasUnknownMigration)
            {
                command.CommandText = """
                    CREATE TABLE __EFMigrationsHistory (MigrationId TEXT PRIMARY KEY, ProductVersion TEXT NOT NULL);
                    INSERT INTO __EFMigrationsHistory VALUES ('20260101000000_Unknown', '10.0.12');
                    """;
                await command.ExecuteNonQueryAsync();
            }
        }

        var originalDatabase = await File.ReadAllBytesAsync(DatabasePath);
        await using var app = new TestWebApp(_storage.FullName);
        var error = Assert.Throws<InvalidOperationException>(() => app.CreateClient());
        Assert.Contains("does not match the supported migration chain", error.Message);
        Assert.Equal(originalDatabase, await File.ReadAllBytesAsync(DatabasePath));
    }

    [Fact]
    public async Task RevertingCacheSchemaPreservesSnapshotsAndTheirObservationCascade()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        var savedUtc = DateTime.UtcNow;
        var snapshot = new CommoditySnapshot
        {
            Region = "eu", HouseId = 123, Ruleset = 15, HouseName = "Auction House", DownloadedUtc = savedUtc,
            Observations = [new CommodityObservation { ItemId = 765, UnitPriceCopper = 100, Quantity = 10 }]
        };
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        db.CommoditySnapshots.Add(snapshot);
        db.ItemTimeSlotStatCache.Add(ItemSlot(savedUtc.AddHours(-1), savedUtc));
        db.ScreenerSlotStatCache.Add(ScreenerSlot(savedUtc.AddHours(-1), savedUtc));
        await db.SaveChangesAsync();

        await db.Database.MigrateAsync(SharedMediaMigration);

        Assert.Equal(SharedMediaMigration, (await db.Database.GetAppliedMigrationsAsync()).Last());
        var savedSnapshot = await db.CommoditySnapshots.AsNoTracking().Include(entry => entry.Observations).SingleAsync();
        Assert.Equal(snapshot.Id, savedSnapshot.Id);
        Assert.Equal(10, Assert.Single(savedSnapshot.Observations).Quantity);
        await db.CommoditySnapshots.ExecuteDeleteAsync();
        Assert.False(await db.CommodityObservations.AnyAsync());
    }

    public void Dispose()
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            ForeignKeys = true
        }.ToString());
        SqliteConnection.ClearPool(connection);
        _storage.Delete(recursive: true);
    }

}
