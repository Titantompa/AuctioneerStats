using System.Data.Common;
using System.Net;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using WoWAHStats.Services;
using static Core.Data.Entities.BattleNetRecipeItemKind;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task CraftingCatalogUsesTheSelectedMarketAndMergesRecipesByProfession()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"),
            tokenStatus: HttpStatusCode.ServiceUnavailable);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var client = app.CreateHttpsClient();
        using var anonymous = await client.GetAsync("/crafting");
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);

        await SeedCraftingMarketAsync(db);
        await app.SeedSessionAsync(client);
        Assert.Contains("href=\"/crafting\">Crafting</a>", await client.GetStringAsync("/"));
        var initial = await client.GetStringAsync("/crafting");
        Assert.Contains("Alchemy", initial);
        Assert.DoesNotContain("Potion", initial);
        var americanPage = await client.GetStringAsync("/crafting?region=US&houseId=123");
        Assert.Contains("US Alchemy", americanPage);
        Assert.DoesNotContain(">Alchemy</button>", americanPage);
        Assert.Contains("No matching recipes", await client.GetStringAsync("/crafting?region=eu&houseId=125"));

        using var scope = app.Services.CreateScope();
        var explorer = scope.ServiceProvider.GetRequiredService<CraftingExplorer>();
        var house = new RecipeMarket("eu", new HouseOption("eu", 123, "Alliance"));
        var market = await explorer.GetMarketAsync(house, default);
        var profession = Assert.Single(market.Professions);
        Assert.Equal(["Additional", "Potion"], profession.Recipes.Select(recipe => recipe.Name));
        Assert.Empty(await db.ScreenerSlotStatCache.ToListAsync());
        Assert.Empty(await db.ItemTimeSlotStatCache.ToListAsync());

        var estimates = await explorer.GetEstimatesAsync(house, profession, default);
        var estimate = Assert.Single(estimates[100]);
        Assert.Equal(new CraftingAmounts(200, 285), estimate.Amounts);
        Assert.Equal(3.5m, estimate.AverageAvailableVolume);
        var cache = await db.ScreenerSlotStatCache.AsNoTracking().OrderBy(row => row.ItemId).ToArrayAsync();
        Assert.Equal([1, 2, 7], cache.Select(row => row.ItemId));
        var potion = Assert.Single(profession.Recipes, recipe => recipe.RecipeId == 100);
        var details = await explorer.GetDetailsAsync(house, potion, default);
        Assert.Equal([1, 2], details.Items.Keys.Order());
        Assert.Equal([1, 2], details.ItemStats.Keys.Order());
        Assert.Equal("Earth Root", details.Items[1].Name);
        Assert.Equal(EuropeanDustIcon, details.Items[1].IconUrl);
        Assert.Equal(new CraftingItemStats(100, 80, 120, 3m), details.ItemStats[1]);
        await explorer.GetEstimatesAsync(house, profession, default);
        Assert.Equal(cache.Select(row => row.Id), await db.ScreenerSlotStatCache.OrderBy(row => row.ItemId)
            .Select(row => row.Id).ToArrayAsync());
        await db.CommodityObservations.Where(row => row.SnapshotId == 1 && row.ItemId == 2).ExecuteDeleteAsync();
        Assert.Empty(await explorer.GetEstimatesAsync(house, profession, default));
    }

    [Fact]
    public async Task RepresentativePricesBackfillExistingRowsAndUseEachItemsObservedHours()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await db.Database.MigrateAsync("20261214154759_RemoveInvalidCraftingRecipes");
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        AddAnalyticsSnapshot(db, May(1, 23), 1000);
        AddAnalyticsSnapshot(db, May(2), 10);
        AddAnalyticsSnapshot(db, May(2).AddMinutes(30), 11);
        AddAnalyticsSnapshot(db, May(4), 15);
        AddAnalyticsSnapshot(db, May(8), 20);
        AddAnalyticsSnapshot(db, May(3), 1, item: 2, quantity: 3);
        AddAnalyticsSnapshot(db, May(3).AddMinutes(30), 2, item: 2, quantity: 1);
        AddAnalyticsSnapshot(db, May(7), 2, item: 2, quantity: 3);
        AddAnalyticsSnapshot(db, May(7).AddMinutes(30), 3, item: 2, quantity: 1);
        AddAnalyticsSnapshot(db, May(9), 0, item: 3);
        await db.SaveChangesAsync();
        var spread = (20m - 10.5m) / 10.5m * 100;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ScreenerSlotStatCache
                (Id, Region, HouseId, ItemId, StartUtc, EndUtc, LowestHourlyP5Copper, HighestHourlyP5Copper, SpreadPercentage)
            VALUES (41, 'eu', 123, 1, {May(2)}, {May(9)}, 11, 20, {spread});
            """);

        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var scope = app.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        var original = await db.ScreenerSlotStatCache.AsNoTracking().SingleAsync();
        Assert.Equal(41, original.Id);
        Assert.Null(original.MedianHourlyP5Copper);
        Assert.Null((await analytics.GetItemStatsAsync("eu", 123, 1, default))!.Screener.MedianHourlyP5Copper);

        var stats = await analytics.GetCraftingItemStatsAsync("eu", 123, [1, 1, 2, 3], default);
        Assert.Equal(2, stats.Count);
        Assert.Equal(new CraftingItemStats(15, 11, 20, 16m / 9), stats[1]);
        Assert.Equal(new CraftingItemStats(2, 2, 3, 8m / 9), stats[2]);
        var rows = await db.ScreenerSlotStatCache.AsNoTracking().OrderBy(row => row.ItemId).ToArrayAsync();
        Assert.Equal(original.Id, rows[0].Id);
        Assert.Equal(Summary(original), Summary(rows[0]));
        Assert.Equal((May(1), May(8), 2L, 3L, 80m), Summary(rows[1]));
        var hit = await analytics.GetCraftingItemStatsAsync("eu", 123, [1, 2], default);
        Assert.Equal(stats, hit);
        var outputVolumeOnly = await analytics.GetCraftingItemStatsAsync("eu", 123, [1, 2], default,
            volumeItemIds: new HashSet<int> { 2 });
        Assert.Equal(stats[1] with { AverageListedUnits = null }, outputVolumeOnly[1]);
        Assert.Equal(stats[2], outputVolumeOnly[2]);
        Assert.Equal(rows.Select(row => row.Id), await db.ScreenerSlotStatCache
            .OrderBy(row => row.ItemId).Select(row => row.Id).ToArrayAsync());
    }

    [Fact]
    public async Task CommodityImportRefreshesTheMedianWithinTheSameWindow()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await AddUserAsync(db, "user", ("eu", 15));
        var time = May(8, 11);
        var price = 100L;
        using var provider = new SimulatedBattleNet(request => request.RequestUri!.AbsolutePath.EndsWith('/')
            ? Json(Index((123, "Alliance Auction House")))
            : CommodityAt(time, price));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var scope = app.Services.CreateScope();
        await WaitForAuditAsync(db, Finished, 1);
        var analytics = scope.ServiceProvider.GetRequiredService<IArbitrageAnalyticsService>();
        Assert.Equal(100, (await analytics.GetCraftingItemStatsAsync("eu", 123, [1], default))[1].UnitPriceCopper);

        (time, price) = (May(8, 12), 149L);
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await WaitForAuditAsync(db, Finished, 2);
        Assert.Empty(await db.ScreenerSlotStatCache.ToListAsync());
        Assert.Equal(new CraftingItemStats(125, 100, 149, 4),
            (await analytics.GetCraftingItemStatsAsync("eu", 123, [1], default))[1]);
        var updated = await db.ScreenerSlotStatCache.AsNoTracking().SingleAsync();
        Assert.Equal((May(2), May(9), 100L, 149L, 49m), Summary(updated));
    }

    [Theory]
    [InlineData(100, 300, 285, 85, "42.5")]
    [InlineData(100, 180, 171, -29, "-14.5")]
    [InlineData(95, 200, 190, 0, "0")]
    public void EstimatesKeepGainsLossesAndBreakEven(int inputPrice, int outputPrice, int revenue, int profit, string roi)
    {
        var recipe = new BattleNetRecipe { Items = [CraftItem(1, Ingredient, 1), CraftItem(1, Ingredient, 1),
            CraftItem(2, Output, 1)] };
        var estimate = Assert.Single(CraftingExplorer.Estimate(recipe,
            new Dictionary<int, CraftingItemStats>
            {
                [1] = new(inputPrice, inputPrice, inputPrice, 8), [2] = new(outputPrice, outputPrice, outputPrice, 4)
            }));
        var amounts = Assert.IsType<CraftingAmounts>(estimate.Amounts);
        Assert.Equal((2m * inputPrice, (decimal)revenue, (decimal)profit),
            (amounts.Cost, amounts.Revenue, amounts.Profit));
        Assert.Equal(decimal.Parse(roi, System.Globalization.CultureInfo.InvariantCulture), amounts.RoiPercentage);
        Assert.Equal(4m, estimate.AverageAvailableVolume);
    }

    [Fact]
    public void FactionOutputsUseOnlyTheirOwnPricesAndRangeMidpoints()
    {
        var recipe = new BattleNetRecipe { Items = [
            CraftItem(1, Ingredient, 2), CraftItem(2, Ingredient, 0.5m),
            CraftItem(3, Output, 10), CraftItem(4, AllianceOutput, null, 1, 2),
            CraftItem(4, AllianceOutput, 1), CraftItem(6, AllianceOutput, 1), CraftItem(5, HordeOutput, 1)] };
        var stats = new Dictionary<int, CraftingItemStats>
        {
            [1] = new(100, 100, 100, 8), [2] = new(11, 11, 11, 6), [3] = new(1000, 1000, 1000, 40),
            [4] = new(300, 300, 300, 9.5m), [5] = new(200, 200, 200, 12), [6] = new(50, 50, 50, 20)
        };
        var estimates = CraftingExplorer.Estimate(recipe, stats);
        Assert.Collection(estimates,
            alliance =>
            {
                Assert.Equal(AllianceOutput, alliance.OutputKind);
                Assert.True(alliance.UsesMidpoint);
                Assert.Equal(new CraftingAmounts(205.5m, 760m), alliance.Amounts);
                Assert.Equal(29.5m, alliance.AverageAvailableVolume);
            },
            horde =>
            {
                Assert.Equal(HordeOutput, horde.OutputKind);
                Assert.False(horde.UsesMidpoint);
                Assert.Equal(new CraftingAmounts(205.5m, 190m), horde.Amounts);
                Assert.Equal(12m, horde.AverageAvailableVolume);
            });
        foreach (var itemId in new[] { 2, 3, 5 })
        {
            var itemStats = stats[itemId];
            stats.Remove(itemId);
            var remaining = CraftingExplorer.Estimate(recipe, stats);
            if (itemId == 5)
                Assert.Equal(AllianceOutput, Assert.Single(remaining).OutputKind);
            else if (itemId == 3)
                Assert.Equal(estimates, remaining);
            else
                Assert.Empty(remaining);
            stats.Add(itemId, itemStats);
        }
    }

    [BrowserFact]
    public async Task BrowserSortsCraftingRecipesAndDiscardsSupersededPrices()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"),
            tokenStatus: HttpStatusCode.ServiceUnavailable);
        var gate = new CraftingPriceGate();
        var detailsGate = new CraftingDetailsGate();
        var recipeGate = new RecipePriceGate();
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider)
        {
            DbInterceptors = [gate, detailsGate, recipeGate]
        };
        await SeedCraftingMarketAsync(db);
        AddVendorRecipe(db);
        await db.BattleNetItems.Where(row => row.ItemId == 1 && row.Namespace == "static-forever-eu")
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.PurchasePriceCopper, 25L)
                .SetProperty(row => row.PurchaseQuantity, 5L));
        await db.BattleNetItems.Where(row => row.ItemId == 2 && row.Namespace == "static-forever-eu")
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.SellPriceCopper, 110L));
        await db.SaveChangesAsync();
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await app.SeedSessionAsync(client);
        await RunBrowserCheckAsync(client, "crafting.cjs");
        Assert.True(gate.Canceled);
        Assert.True(recipeGate.Canceled);
        var prices = await db.ScreenerSlotStatCache.AsNoTracking().OrderBy(row => row.HouseId).ThenBy(row => row.ItemId)
            .Select(row => new { row.HouseId, row.ItemId, row.MedianHourlyP5Copper }).ToListAsync();
        Assert.Equal([(113, 1, 100L), (113, 2, 180L), (123, 1, 100L), (123, 2, 300L), (123, 7, 400L)],
            prices.Select(row => (row.HouseId, row.ItemId, row.MedianHourlyP5Copper!.Value)));
    }

    private static async Task SeedCraftingMarketAsync(AppDbContext db)
    {
        db.AuctionHouses.AddRange(new[] { 113, 123, 125 }.Select(id => new AuctionHouse { Region = "eu", HouseId = id }));
        db.AuctionHouses.Add(new AuctionHouse { Region = "us", HouseId = 123 });
        AddScreenerSnapshot(db, 1, May(8), [Listing(1, 80, 4), Listing(2, 300, 6), Listing(2, 350, 1), Listing(7, 400, 1),
            Listing(8, 200, 1), Listing(11, 0, 1)],
            houseName: "Alliance");
        AddScreenerSnapshot(db, 2, May(8), [Listing(1, 100, 4), Listing(2, 180, 6), Listing(9, 100, 1)], houseId: 113);
        AddScreenerSnapshot(db, 3, May(8), [Listing(1, 400, 4), Listing(8, 200, 6)], region: "us");
        AddScreenerSnapshot(db, 4, May(8), [], houseId: 125);
        AddScreenerSnapshot(db, 5, May(8, 1), [Listing(1, 120, 2), Listing(2, 0, 100)], houseName: "Alliance");
        var root = CatalogItem(1, "Earth Root", 7, 9);
        root.MediaId = 101;
        db.BattleNetItems.AddRange(root, CatalogItem(2, "Tonic", 7, 9),
            CatalogItem(7, "Other Input", 7, 9), CatalogItem(9, "Horde Input", 7, 9),
            CatalogItem(10, "Other Output", 7, 9), CatalogItem(11, "Unpriced Output", 7, 9),
            CatalogItem(1, "US Root", 7, 9, "us"), CatalogItem(8, "US Output", 7, 9, "us"));
        db.BattleNetMedia.Add(DashboardMedia(101, EuropeanDustIcon));
        AddCraftingBranches(db, "eu", "Alchemy", (11, "Basics", [100, 101, 103, 104, 105]),
            (12, "Shared", [100]), (13, "More", [102]));
        AddCraftingBranches(db, "us", "US Alchemy", (11, "US Basics", [100]));
        AddRecipe(db, "eu", 100, "Potion", CraftItem(1, Ingredient, null, 1, 3), CraftItem(2, Output, 1));
        AddRecipe(db, "eu", 101, "Attunement", CraftItem(1, Ingredient, null, 1, 3), CraftItem(8, Output, 1));
        AddRecipe(db, "eu", 102, "Additional", CraftItem(7, Ingredient, 1), CraftItem(2, Output, 1));
        AddRecipe(db, "eu", 103, "Horde only", CraftItem(9, Ingredient, 1), CraftItem(10, Output, 1));
        AddRecipe(db, "eu", 105, "Unpriced", CraftItem(1, Ingredient, 1), CraftItem(11, Output, 1));
        AddRecipe(db, "us", 100, "US Potion", CraftItem(1, Ingredient, 1), CraftItem(8, Output, 1));
        await db.SaveChangesAsync();
    }

    private static BattleNetRecipeItem CraftItem(int id, BattleNetRecipeItemKind kind, decimal? quantity,
        decimal? low = null, decimal? high = null) =>
        new() { ItemId = id, Kind = kind, Quantity = quantity, MinimumQuantity = low, MaximumQuantity = high };

    private static void AddRecipe(AppDbContext db, string region, int id, string name, params BattleNetRecipeItem[] items)
    {
        for (var position = 0; position < items.Length; position++)
            items[position].Position = position;
        db.BattleNetRecipes.Add(new BattleNetRecipe
        {
            Namespace = $"static-forever-{region}", Locale = "en_GB", RecipeId = id, Name = name,
            DownloadedUtc = May(8), Items = [.. items]
        });
    }

    private static void AddCraftingBranches(AppDbContext db, string region, string name,
        params (int Id, string Name, int[] Recipes)[] tiers)
    {
        var ns = $"static-forever-{region}";
        db.BattleNetProfessions.Add(new BattleNetProfession
        {
            Namespace = ns, Locale = "en_GB", ProfessionId = 1, Name = name, DownloadedUtc = May(8)
        });
        db.BattleNetSkillTiers.AddRange(tiers.Select(tier => new BattleNetSkillTier
        {
            Namespace = ns, Locale = "en_GB", ProfessionId = 1, SkillTierId = tier.Id, Name = tier.Name,
            DownloadedUtc = May(8), Recipes = tier.Recipes.Select(id => new BattleNetSkillTierRecipe { RecipeId = id }).ToList()
        }));
    }

    private sealed class CraftingPriceGate : DbCommandInterceptor
    {
        private int _hordeReads;
        public bool Canceled { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("AS \"Latest\"", StringComparison.Ordinal)
                || !command.Parameters.Contains("@houseId"))
                return result;

            var houseId = command.Parameters["@houseId"].Value;
            if (houseId is 123 && !Canceled)
            {
                try
                {
                    await new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task
                        .WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    Canceled = true;
                    throw;
                }
            }
            if (houseId is 113 && Interlocked.Increment(ref _hordeReads) == 1)
                throw new InvalidOperationException("Synthetic profession load failure");

            return result;
        }
    }

    private sealed class CraftingDetailsGate : DbCommandInterceptor
    {
        private int _reads;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("FROM \"BattleNetMedia\"", StringComparison.Ordinal)
                || !command.CommandText.Contains("FROM \"BattleNetItems\"", StringComparison.Ordinal)
                || Interlocked.Increment(ref _reads) != 1)
                return result;

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            throw new InvalidOperationException("Synthetic recipe details load failure");
        }
    }

    private sealed class RecipePriceGate : DbCommandInterceptor
    {
        private int _reads;
        public bool Canceled { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("FROM \"RecipeProfitCache\"", StringComparison.Ordinal)
                || Interlocked.Increment(ref _reads) != 1)
                return result;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Canceled = true;
                throw;
            }
            return result;
        }
    }
}
