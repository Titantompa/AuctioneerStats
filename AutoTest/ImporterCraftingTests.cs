using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    private const string CraftingIndex = "/data/wow/profession/index";
    private static readonly DateTimeOffset CraftingValidator = new(2025, 11, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ImportsAllListedTiersAndSavesCompleteRecipesWithoutMarketData()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedCraftingItemsAsync(db, 7, 8, 9, 10);
        db.BattleNetItems.AddRange(CatalogItem(11, "US output", 7, 9, "us"),
            CatalogItem(11, "French output", 7, 9, locale: "fr_FR"));
        await db.SaveChangesAsync();
        var requests = new ConcurrentQueue<string>();
        using var provider = CraftingProvider(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Enqueue(path);
            return path switch
            {
                CraftingIndex => ProfessionIndex(1, 2, 3, 4),
                "/data/wow/profession/1" => Profession(1, (11, "Classic Smithing"), (12, "Forever Smithing"), (13, "Smithing")),
                "/data/wow/profession/2" => Profession(2, (21, "Mining")),
                "/data/wow/profession/3" => Profession(3, (31, "Forever Tailoring")),
                "/data/wow/profession/4" => Profession(4),
                "/data/wow/profession/1/skill-tier/11" => Tier(11, [100]),
                "/data/wow/profession/1/skill-tier/12" => Tier(12, [100, 101, 102], [100, 103, 105, 106, 108, 109]),
                "/data/wow/profession/1/skill-tier/13" => Tier(13, [107]),
                "/data/wow/profession/2/skill-tier/21" => Tier(21, [100, 104]),
                "/data/wow/profession/3/skill-tier/31" => Tier(31, []),
                "/data/wow/recipe/100" => Json("""
                    {"id":100,"name":"Polished ingot","reagents":[{"reagent":{"id":7},"quantity":4}],
                    "crafted_item":{"id":8},"crafted_quantity":{"minimum":1.0,"maximum":3.0}}
                    """),
                "/data/wow/recipe/101" => Json("""
                    {"id":101,"name":"Faction recipe","reagents":[{"reagent":{"id":7},"quantity":2}],"alliance_crafted_item":{"id":9},
                    "horde_crafted_item":{"id":10},"crafted_quantity":{"value":2}}
                    """),
                "/data/wow/recipe/102" => Json("""{"id":102,"name":"No reagents field","crafted_item":{"id":9},"crafted_quantity":{"value":1}}"""),
                "/data/wow/recipe/103" => Json("""{"id":103,"name":"Missing output","reagents":[{"reagent":{"id":7},"quantity":1}],"crafted_quantity":{"value":1}}"""),
                "/data/wow/recipe/104" => Json("""{"id":104,"name":"Missing reagent quantity","reagents":[{"reagent":{"id":7}}],"crafted_item":{"id":9},"crafted_quantity":{"value":1}}"""),
                "/data/wow/recipe/105" => Json("""{"id":105,"name":"Zero reagent","reagents":[{"reagent":{"id":7},"quantity":0}],"crafted_item":{"id":9},"crafted_quantity":1}"""),
                "/data/wow/recipe/106" => Json("""{"id":106,"name":"Zero output","reagents":[{"reagent":{"id":7},"quantity":1}],"crafted_item":{"id":9},"crafted_quantity":{"value":0,"minimum":1,"maximum":2}}"""),
                "/data/wow/recipe/107" => Json("""{"id":107,"name":"Unknown output","reagents":[{"reagent":{"id":7},"quantity":1}],"crafted_item":{"id":11},"crafted_quantity":1}"""),
                "/data/wow/recipe/108" => Json("""{"id":108,"name":"Zero lower bound","reagents":[{"reagent":{"id":7},"quantity":1}],"horde_crafted_item":{"id":9},"crafted_quantity":{"minimum":0,"maximum":2}}"""),
                "/data/wow/recipe/109" => Json("""{"id":109,"name":"Empty ingredient list","reagents":[],"crafted_item":{"id":9},"crafted_quantity":1}"""),
                _ => throw new InvalidOperationException(path)
            };
        });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        _ = app.Services;
        await WaitForAuditAsync(db, Finished, 1);

        Assert.Equal([CraftingIndex, "/data/wow/profession/1", "/data/wow/profession/1/skill-tier/11",
            "/data/wow/profession/1/skill-tier/12", "/data/wow/profession/1/skill-tier/13",
            "/data/wow/profession/2", "/data/wow/profession/2/skill-tier/21", "/data/wow/profession/3",
            "/data/wow/profession/3/skill-tier/31", "/data/wow/profession/4"], requests.Take(10));
        Assert.Equal(Enumerable.Range(100, 10).Select(id => $"/data/wow/recipe/{id}"), requests.Skip(10).Order());
        var index = await db.BattleNetProfessionIndexes.SingleAsync();
        Assert.Equal([1, 2, 3, 4], index.ProfessionIds);
        var tierIds = await db.BattleNetSkillTiers.OrderBy(tier => tier.SkillTierId).Select(tier => tier.SkillTierId).ToArrayAsync();
        Assert.Equal([11, 12, 13, 21, 31], tierIds);
        Assert.Equal(3, await db.BattleNetSkillTierRecipes.CountAsync(row => row.RecipeId == 100));
        Assert.Equal(12, await db.BattleNetSkillTierRecipes.CountAsync());
        Assert.Empty(await db.CommodityObservations.ToListAsync());
        var recipes = await db.BattleNetRecipes.Include(recipe => recipe.Items).OrderBy(recipe => recipe.RecipeId).ToArrayAsync();
        Assert.Equal([100, 101], recipes.Select(recipe => recipe.RecipeId));
        Assert.True(await db.BattleNetSkillTierRecipes.AnyAsync(row => row.RecipeId == 107));
        Assert.False(await db.BattleNetRecipeItems.AnyAsync(row => row.RecipeId == 107));
        var retry = await db.BattleNetCraftingRetries.SingleAsync(row => row.Resource == "recipe/107");
        Assert.Equal(app.Clock.GetUtcNow().UtcDateTime.AddDays(7), retry.RetryAfterUtc);
        Assert.All(recipes, recipe =>
        {
            Assert.Equal(("static-forever-eu", "en_GB"), (recipe.Namespace, recipe.Locale));
            Assert.Equal(DateTimeKind.Utc, recipe.DownloadedUtc.Kind);
        });
        var ingredient = Assert.Single(recipes[0].Items, row => row.Kind == BattleNetRecipeItemKind.Ingredient);
        Assert.Equal((7, 4m), (ingredient.ItemId, ingredient.Quantity!.Value));
        var output = Assert.Single(recipes[0].Items, row => row.Kind == BattleNetRecipeItemKind.Output);
        Assert.Equal((8, 1m, 3m), (output.ItemId, output.MinimumQuantity!.Value, output.MaximumQuantity!.Value));
        Assert.All(recipes[1].Items, row => Assert.Equal(2m, row.Quantity));
        Assert.Contains(recipes[1].Items, row => row.Kind == BattleNetRecipeItemKind.AllianceOutput && row.ItemId == 9);
        Assert.Contains(recipes[1].Items, row => row.Kind == BattleNetRecipeItemKind.HordeOutput && row.ItemId == 10);

        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        Assert.Matches(@"<dt>Tracked Recipes</dt>\s*<dd>2</dd>", await client.GetStringAsync("/"));

        await SeedCraftingItemsAsync(db, 11);
        app.Clock.Advance(TimeSpan.FromDays(7));
        await WaitForAuditAsync(db, Finished, 2);
        Assert.True(await db.BattleNetRecipes.AnyAsync(recipe => recipe.RecipeId == 107));
    }

    [Fact]
    public async Task EnrichesRecipeItemsFromSearchAndDetailsAndRetriesWithoutLosingPrices()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedCraftingItemsAsync(db, 7);
        await AddUserAsync(db, "user", ("eu", 15));
        var details = new ConcurrentQueue<int>();
        var phase = 0;
        using var provider = new SimulatedBattleNet(
            request => request.RequestUri!.AbsolutePath.EndsWith('/') ? Json(Index((123, "Alliance")))
                : phase == 1 ? Commodities(7) : Commodities(),
            catalog: (request, _) =>
            {
                var ids = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.RequestUri!.Query)["id"].ToString();
                return Task.FromResult(ids switch
                {
                    "9||10" => Json($$"""{"pageCount":1,"results":[{"data":{{Item(9, ""","purchase_price":22,"purchase_quantity":2,"sell_price":20""")}}}]}"""),
                    "7" => Json($$"""{"pageCount":1,"results":[{"data":{{Item(7, "")}}}]}"""),
                    _ => Json("""{"pageCount":0,"results":[]}""")
                });
            },
            crafting: (request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
            {
                CraftingIndex => ProfessionIndex(1),
                "/data/wow/profession/1" => Profession(1, (11, "Forever Smithing")),
                "/data/wow/profession/1/skill-tier/11" => Tier(11, [100, 101]),
                "/data/wow/recipe/100" => Recipe(100),
                "/data/wow/recipe/101" => Json("""{"id":101,"name":"Other recipe","reagents":[{"reagent":{"id":7},"quantity":1}],"crafted_item":{"id":10},"crafted_quantity":1}"""),
                _ => throw new InvalidOperationException()
            }),
            itemDetails: request =>
            {
                var id = int.Parse(request.RequestUri!.Segments[^1]);
                details.Enqueue(id);
                return (phase, id) switch
                {
                    (0, 7) => Json(Item(7, ""","purchase_price":25,"purchase_quantity":5,"sell_price":1""")),
                    (0, 10) => Json(Item(10, ""","purchase_price":20,"sell_price":-1""")),
                    (1, 7) => new HttpResponseMessage(HttpStatusCode.BadGateway),
                    (2, 7) => Json(Item(7, ""","purchase_price":32,"purchase_quantity":4,"sell_price":1.5""")),
                    _ => Json(Item(id, ""))
                };
            });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        _ = app.Services;
        await WaitForAuditAsync(db, Finished, 1);
        Assert.Equal([7, 10], details.Order());
        Assert.Equal(2, await db.BattleNetRecipes.CountAsync());
        Assert.Empty(await db.CommodityObservations.ToListAsync());
        Assert.Equal((25L, 5L, 1L), await Prices(7));
        Assert.Equal((22L, 2L, 20L), await Prices(9));
        Assert.Equal((20L, null, null), await Prices(10));
        Assert.NotNull((await GetItem(10)).PricingCheckedUtc);

        var old = app.Clock.GetUtcNow().UtcDateTime.AddDays(-22);
        await db.BattleNetItems.Where(row => row.ItemId != 10)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.PricingCheckedUtc, old));
        phase = 1;
        app.Clock.Advance(TimeSpan.FromDays(7));
        await WaitForAuditAsync(db, Finished, 2);
        Assert.Equal((25L, 5L, 1L), await Prices(7));
        Assert.Equal(old, (await GetItem(7)).PricingCheckedUtc);
        Assert.Equal((null, null, null), await Prices(9));
        Assert.Equal(app.Clock.GetUtcNow().UtcDateTime, (await GetItem(9)).PricingCheckedUtc);
        Assert.True(await db.BattleNetCraftingRetries.AnyAsync(row => row.Resource == "item/7"));
        Assert.True(await db.CommodityObservations.AnyAsync(row => row.ItemId == 7));

        phase = 2;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 3);
        Assert.Equal((32L, 4L, null), await Prices(7));
        Assert.False(await db.BattleNetCraftingRetries.AnyAsync(row => row.Resource == "item/7"));

        Task<BattleNetItem> GetItem(int id) => db.BattleNetItems.AsNoTracking().SingleAsync(row => row.ItemId == id);
        async Task<(long?, long?, long?)> Prices(int id)
        {
            var item = await GetItem(id);
            return (item.PurchasePriceCopper, item.PurchaseQuantity, item.SellPriceCopper);
        }

        static string Item(int id, string prices) => $$"""
            {"id":{{id}},"name":"Catalog item {{id}}","item_class":{"id":7},"item_subclass":{"id":9},
            "quality":{"type":"COMMON"},"level":1{{prices}}}
            """;
    }

    [Fact]
    public async Task RechecksDiscoveryOnStartupAndRenewsDueBodiesAfterConditionalResponses()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedCraftingItemsAsync(db, 7, 9);
        var requests = new ConcurrentQueue<(string Path, DateTimeOffset? Validator)>();
        var phase = 0;
        using var provider = CraftingProvider(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Enqueue((path, request.Headers.IfModifiedSince));
            if (request.Headers.IfModifiedSince.HasValue)
                return new HttpResponseMessage(HttpStatusCode.NotModified);

            var response = path switch
            {
                CraftingIndex => ProfessionIndex(1),
                "/data/wow/profession/1" => Profession(1, (11, "Forever Smithing"), (12, "Forever Mining")),
                "/data/wow/profession/1/skill-tier/11" => Tier(11, [100, 101, 102, 103, 104]),
                "/data/wow/profession/1/skill-tier/12" => Tier(12, [100, 101, 102, 103, 104]),
                "/data/wow/recipe/103" when phase == 0 => new HttpResponseMessage(HttpStatusCode.BadGateway),
                "/data/wow/recipe/104" => Json("""{"id":104,"name":"Missing output quantity","reagents":[{"reagent":{"id":7},"quantity":1}],"crafted_item":{"id":9}}"""),
                _ when path.StartsWith("/data/wow/recipe/", StringComparison.Ordinal) => Recipe(int.Parse(path.Split('/')[^1])),
                _ => throw new InvalidOperationException(path)
            };
            response.Content.Headers.LastModified = CraftingValidator;
            return response;
        });

        DateTime started;
        await using (var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider))
        {
            started = app.Clock.GetUtcNow().UtcDateTime;
            _ = app.Services;
            await WaitForAuditAsync(db, Finished, 1);
        }

        // The extra half hour is inside the cleanup lookahead, and outside a plain seven-day refresh window.
        var due = started.AddDays(-23).AddMinutes(30);
        await db.BattleNetProfessions.ExecuteUpdateAsync(update => update.SetProperty(row => row.DownloadedUtc, due));
        await db.BattleNetRecipes.Where(recipe => recipe.RecipeId == 100)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.DownloadedUtc, due));
        requests.Clear();
        phase = 1;
        await using var restarted = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, runCleanup: true)
        {
            CommodityPollingInterval = "8.00:00:00"
        };
        _ = restarted.Services;
        await WaitForAuditAsync(db, Finished, 2);

        Assert.Equal([
            (CraftingIndex, CraftingValidator),
            ("/data/wow/profession/1", CraftingValidator),
            ("/data/wow/profession/1", null),
            ("/data/wow/profession/1/skill-tier/11", CraftingValidator),
            ("/data/wow/profession/1/skill-tier/12", CraftingValidator)
        ], requests.Take(5));
        Assert.Equal([CraftingValidator, null], requests.Where(row => row.Path.EndsWith("/100")).Select(row => row.Validator));
        Assert.Single(requests, row => row.Path.EndsWith("/103"));
        Assert.DoesNotContain(requests, row => row.Path.EndsWith("/101") || row.Path.EndsWith("/102") || row.Path.EndsWith("/104"));
        var renewed = await db.BattleNetRecipes.AsNoTracking().SingleAsync(recipe => recipe.RecipeId == 100);
        Assert.Equal(started, renewed.DownloadedUtc);
        Assert.Equal(CraftingValidator.UtcDateTime, renewed.LastModifiedUtc);
        Assert.Equal(DateTimeKind.Utc, renewed.LastModifiedUtc!.Value.Kind);
        Assert.Equal(started, (await db.BattleNetProfessionIndexes.AsNoTracking().SingleAsync()).DownloadedUtc);

        requests.Clear();
        restarted.Clock.Advance(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(30));
        await Task.Delay(TimeSpan.FromMilliseconds(150));
        Assert.Empty(requests);
        restarted.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 3);
        Assert.Contains((CraftingIndex, CraftingValidator), requests);
        Assert.Contains(("/data/wow/recipe/104", null), requests);
        Assert.Equal(started, (await db.BattleNetProfessionIndexes.AsNoTracking().SingleAsync()).DownloadedUtc);
    }

    [Fact]
    public async Task ReconcilesSuccessfulListingsAndRetriesMissingRecipeAfterBackoff()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedCraftingItemsAsync(db, 7, 9);
        var requested = new ConcurrentQueue<string>();
        var phase = 0;
        using var provider = CraftingProvider(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            requested.Enqueue(path);
            return path switch
            {
                CraftingIndex => ProfessionIndex(1),
                "/data/wow/profession/1" => phase < 3
                    ? Profession(1, (11, "Blacksmithing"), (12, "Mining"))
                    : Profession(1, (11, "Blacksmithing")),
                "/data/wow/profession/1/skill-tier/11" => phase == 0 ? Tier(11, [100, 101, 102, 103, 104, 105]) : Tier(11, [101, 102, 103, 105, 106]),
                "/data/wow/profession/1/skill-tier/12" => phase == 0 ? Tier(12, [100]) : Json("""{"id":12,"name":"Malformed"}"""),
                "/data/wow/recipe/101" when phase == 1 => new HttpResponseMessage(HttpStatusCode.NotFound),
                "/data/wow/recipe/102" when phase > 0 => Json("""{"id":102,"name":"Now has zero output","reagents":[{"reagent":{"id":7},"quantity":1}],"crafted_item":{"id":9},"crafted_quantity":0}"""),
                "/data/wow/recipe/103" when phase == 1 => new HttpResponseMessage(HttpStatusCode.BadGateway),
                "/data/wow/recipe/106" when phase == 1 => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                    { Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(1)) } },
                _ when path.StartsWith("/data/wow/recipe/", StringComparison.Ordinal) => Recipe(int.Parse(path.Split('/')[^1])),
                _ => throw new InvalidOperationException(path)
            };
        });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        _ = app.Services;
        await WaitForAuditAsync(db, Finished, 1);
        phase = 1;
        // Detail downloads are fresh during the first window and due at the weekly check.
        await db.BattleNetRecipes.ExecuteUpdateAsync(update => update.SetProperty(row => row.DownloadedUtc,
            app.Clock.GetUtcNow().UtcDateTime.AddDays(-20)));
        app.Clock.Advance(TimeSpan.FromDays(7));
        await WaitForAuditAsync(db, Finished, 2);

        var recipeIds = await db.BattleNetRecipes.OrderBy(row => row.RecipeId).Select(row => row.RecipeId).ToArrayAsync();
        Assert.Equal([100, 103, 105], recipeIds);
        Assert.Single(await db.BattleNetSkillTierRecipes.Where(row => row.RecipeId == 100).ToListAsync());
        Assert.True(await db.BattleNetSkillTierRecipes.AnyAsync(row => row.RecipeId == 101));
        Assert.False(await db.BattleNetRecipeItems.AnyAsync(row => row.RecipeId == 101 || row.RecipeId == 102 || row.RecipeId == 104));
        requested.Clear();
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await Task.Delay(TimeSpan.FromMilliseconds(150));
        Assert.Empty(requested);
        phase = 2;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 3);
        Assert.Contains("/data/wow/recipe/101", requested);
        Assert.Contains("/data/wow/recipe/103", requested);
        Assert.Contains("/data/wow/recipe/106", requested);
        Assert.DoesNotContain(CraftingIndex, requested);
        Assert.DoesNotContain("/data/wow/recipe/102", requested);
        recipeIds = await db.BattleNetRecipes.OrderBy(row => row.RecipeId).Select(row => row.RecipeId).ToArrayAsync();
        Assert.Equal([100, 101, 103, 105, 106], recipeIds);

        phase = 3;
        app.Clock.Advance(TimeSpan.FromDays(7) - TimeSpan.FromHours(1));
        await WaitForAuditAsync(db, Finished, 4);
        Assert.False(await db.BattleNetSkillTiers.AnyAsync(row => row.SkillTierId == 12));
        Assert.False(await db.BattleNetSkillTierRecipes.AnyAsync(row => row.RecipeId == 100));
        Assert.False(await db.BattleNetRecipeItems.AnyAsync(row => row.RecipeId == 100));
    }

    [Fact]
    public async Task CleanupUsesDownloadTimeAndForcesAFullResponseWhenA304LosesItsSavedBody()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        var indexRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseIndex = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var validators = new ConcurrentQueue<DateTimeOffset?>();
        using var provider = new SimulatedBattleNet(request => throw new InvalidOperationException(request.RequestUri!.AbsolutePath),
            crafting: async (request, token) =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == CraftingIndex)
                {
                    validators.Enqueue(request.Headers.IfModifiedSince);
                    if (request.Headers.IfModifiedSince.HasValue)
                    {
                        indexRequested.SetResult();
                        await releaseIndex.Task.WaitAsync(token);
                        return new HttpResponseMessage(HttpStatusCode.NotModified);
                    }

                    return ProfessionIndex(1);
                }

                return path switch
                {
                    "/data/wow/profession/1" => Profession(1, (11, "Forever Smithing")),
                    "/data/wow/profession/1/skill-tier/11" => Tier(11, [100, 101]),
                    "/data/wow/recipe/100" => Recipe(100),
                    _ => throw new InvalidOperationException(path)
                };
            });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, runCleanup: true);
        var now = app.Clock.GetUtcNow().UtcDateTime;
        var cutoff = now.AddDays(-30).AddHours(1);
        await SeedCraftingItemsAsync(db, 7, 9);
        var expiringItem = CatalogItem(10, "Expiring output", 7, 9);
        expiringItem.DownloadedUtc = cutoff.AddHours(1);
        db.BattleNetItems.Add(expiringItem);
        db.BattleNetProfessionIndexes.Add(new BattleNetProfessionIndex
        {
            Namespace = "static-forever-eu", Locale = "en_GB", ProfessionIds = [1],
            DownloadedUtc = now, LastModifiedUtc = CraftingValidator.UtcDateTime
        });
        db.BattleNetSkillTiers.Add(new BattleNetSkillTier
        {
            Namespace = "static-forever-eu", Locale = "en_GB", ProfessionId = 1, SkillTierId = 11, DownloadedUtc = now,
            Recipes = [new() { RecipeId = 100 }, new() { RecipeId = 101 }, new() { RecipeId = 102 }]
        });
        db.BattleNetRecipes.AddRange(SavedRecipe(100, cutoff, now), SavedRecipe(101, now, CraftingValidator.UtcDateTime),
            SavedRecipe(102, now, CraftingValidator.UtcDateTime, outputId: 10));
        await db.SaveChangesAsync();

        _ = app.Services;
        try
        {
            await indexRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(await db.BattleNetRecipeItems.AnyAsync(row => row.RecipeId == 100));
            Assert.True(await db.BattleNetRecipeItems.AnyAsync(row => row.RecipeId == 101));
            Assert.True(await db.BattleNetRecipeItems.AnyAsync(row => row.RecipeId == 102));
            await db.BattleNetProfessionIndexes.ExecuteUpdateAsync(update =>
                update.SetProperty(row => row.DownloadedUtc, cutoff.AddHours(1)));
            await WaitForCleanupTimerAsync(app.Clock);
            app.Clock.Advance(TimeSpan.FromHours(1));
            await WaitForCleanupTimerAsync(app.Clock);
            Assert.False(await db.BattleNetProfessionIndexes.AnyAsync());
            Assert.False(await db.BattleNetRecipes.AnyAsync(row => row.RecipeId == 102));
            Assert.False(await db.BattleNetRecipeItems.AnyAsync(row => row.RecipeId == 102));
            Assert.True(await db.BattleNetSkillTierRecipes.AnyAsync(row => row.RecipeId == 102));
        }
        finally
        {
            releaseIndex.TrySetResult();
        }

        await WaitForAuditAsync(db, Finished, 1);
        Assert.Equal([CraftingValidator, null], validators);
        var index = await db.BattleNetProfessionIndexes.AsNoTracking().SingleAsync();
        Assert.Equal(now.AddHours(1), index.DownloadedUtc);
        var recipe = await db.BattleNetRecipes.AsNoTracking().SingleAsync(row => row.RecipeId == 100);
        Assert.Equal(now.AddHours(1), recipe.DownloadedUtc);

        static BattleNetRecipe SavedRecipe(int id, DateTime downloaded, DateTime lastModified, int outputId = 9) => new()
        {
            Namespace = "static-forever-eu", Locale = "en_GB", RecipeId = id,
            DownloadedUtc = downloaded, LastModifiedUtc = lastModified,
            Items =
            [
                new() { ItemId = 7, Kind = BattleNetRecipeItemKind.Ingredient, Quantity = 1m },
                new() { Position = 1, ItemId = outputId, Kind = BattleNetRecipeItemKind.Output, Quantity = 2m }
            ]
        };
    }

    [Fact]
    public async Task CraftingRequestsShareTheSlidingRateAndConcurrencyLimits()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        var starts = new ConcurrentQueue<long>();
        var tenActive = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inFlight = 0;
        using var provider = new SimulatedBattleNet(request => throw new InvalidOperationException(request.RequestUri!.AbsolutePath),
            crafting: async (request, token) =>
            {
                starts.Enqueue(Stopwatch.GetTimestamp());
                if (Interlocked.Increment(ref inFlight) == 10)
                    tenActive.TrySetResult();
                try
                {
                    var path = request.RequestUri!.AbsolutePath;
                    if (path == CraftingIndex)
                        return ProfessionIndex(1);
                    if (path == "/data/wow/profession/1")
                        return Profession(1, (11, "Forever Smithing"));
                    if (path == "/data/wow/profession/1/skill-tier/11")
                        return Tier(11, Enumerable.Range(100, 14).ToArray());

                    await release.Task.WaitAsync(token);
                    return Recipe(int.Parse(path.Split('/')[^1]));
                }
                finally
                {
                    Interlocked.Decrement(ref inFlight);
                }
            });
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        _ = app.Services;
        try
        {
            await tenActive.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(TimeSpan.FromMilliseconds(150));
            Assert.Equal(13, starts.Count);
        }
        finally
        {
            release.TrySetResult();
        }
        await WaitForAuditAsync(db, Finished, 1);
        var times = starts.ToArray();
        Assert.Equal(17, times.Length);
        for (var index = 10; index < times.Length; index++)
            Assert.True(Stopwatch.GetElapsedTime(times[index - 10], times[index]) >= TimeSpan.FromSeconds(1));
    }

    private static SimulatedBattleNet CraftingProvider(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(request => throw new InvalidOperationException(request.RequestUri!.AbsolutePath),
            crafting: (request, _) => Task.FromResult(respond(request)));

    private static async Task SeedCraftingItemsAsync(AppDbContext db, params int[] ids)
    {
        var now = new ImportClock().GetUtcNow().UtcDateTime;
        foreach (var id in ids)
        {
            var item = CatalogItem(id, $"Crafting item {id}", 7, 9);
            item.DownloadedUtc = now;
            db.BattleNetItems.Add(item);
        }
        await db.SaveChangesAsync();
    }

    private static HttpResponseMessage ProfessionIndex(params int[] ids) =>
        Json(JsonSerializer.Serialize(new { professions = ids.Select(id => new { id }) }));

    private static HttpResponseMessage Profession(int id, params (int Id, string Name)[] tiers) =>
        Json(JsonSerializer.Serialize(new { id, name = "Profession", skill_tiers = tiers.Select(tier => new { id = tier.Id, name = tier.Name }) }));

    private static HttpResponseMessage Tier(int id, params int[][] categories) =>
        Json(JsonSerializer.Serialize(new
        {
            id, name = "Skill tier",
            categories = categories.Select(ids => new { recipes = ids.Select(recipeId => new { id = recipeId }) })
        }));

    private static HttpResponseMessage Recipe(int id) =>
        Json($$$"""{"id":{{{id}}},"name":"Recipe","reagents":[{"reagent":{"id":7},"quantity":1}],"crafted_item":{"id":9},"crafted_quantity":{"value":2}}""");
}
