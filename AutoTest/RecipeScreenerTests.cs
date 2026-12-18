using System.Data.Common;
using System.Net;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using WoWAHStats.Components.Pages;
using WoWAHStats.Services;
using static Core.Data.Entities.BattleNetRecipeItemKind;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task DashboardRecipeSearchUsesRegionalNamesAndSharedSameHourCache()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedRecipeScreenerAsync(db);
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"),
            tokenStatus: HttpStatusCode.ServiceUnavailable);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        var dashboard = await client.GetStringAsync("/?q=root&region=eu&houseId=123");
        Assert.Contains("Market screener", dashboard);
        Assert.Contains("P5 spread", dashboard);
        Assert.Contains("href=\"/item/1?region=eu&amp;houseId=123\"", dashboard);

        await using var scope = app.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<RecipeProfit>();
        var house = new HouseOption("eu", 123, "Alliance");
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test offset", TimeSpan.FromMinutes(330), "Test offset", "Test offset");
        Task<RecipeScreenerResult> Search(string name, HouseOption? market = null) =>
            service.SearchAsync(market ?? house, name, Lookback.SevenDays, zone, DayMode.Compare, default);

        Assert.Empty((await Search("  ")).Rows);
        Assert.False((await Search("_oot")).HasMatches);
        Assert.False((await Search("ignored output")).HasMatches);
        Assert.False((await Search("French Elixir")).HasMatches);
        Assert.Empty(await db.RecipeProfitCache.ToListAsync());

        var output = await Search(" ToNiC ");
        Assert.True(output.HasMatches);
        Assert.Equal(new LocalWindow(new(2026, 5, 4), new(2026, 5, 10)), output.Window);
        Assert.Equal([DayGroup.Weekday, DayGroup.Weekend], output.Rows.Select(row => row.Day));
        Assert.All(output.Rows, row =>
        {
            Assert.Equal(100, row.RecipeId);
            Assert.Equal(AllianceOutput, row.Kind);
            Assert.True(row.UsesMidpoint);
        });
        Assert.Equal(new RecipeBestHour(7, 1, .95m / 19m * 100, false), output.Rows[0].Best);
        Assert.Equal(new RecipeBestHour(6, 4, 3.5m / 25m * 100, false), output.Rows[1].Best);
        var entry = await db.RecipeProfitCache.AsNoTracking().SingleAsync();

        var detail = (await service.GetViewAsync(house, 100, output.Window!.Value, zone, DayMode.Compare, default))!;
        Assert.Equal(output.Rows[0].Best, detail.Groups[0].Alternatives.Single(sell => sell.Kind == AllianceOutput).BestSameHour);
        Assert.Equal(entry.Id, (await db.RecipeProfitCache.AsNoTracking().SingleAsync()).Id);

        var input = await Search("éARTH ROOT %");
        Assert.Equal(4, input.Rows.Length);
        Assert.All(input.Rows, row => Assert.Equal(100, row.RecipeId));
        Assert.Contains(input.Rows, row => row.Kind == HordeOutput && row.Day == DayGroup.Weekend && row.Best.Profit == -15);
        Assert.Equal(output.Rows, (await Search("Tonic")).Rows);
        Assert.Empty((await Search("Unpriced Elixir")).Rows);
        Assert.True((await Search("Unpriced Elixir")).HasMatches);

        var otherHouse = await Search("Elixir", new("eu", 113, "Horde"));
        Assert.True(otherHouse.HasMatches);
        Assert.Empty(otherHouse.Rows);
        var otherRegion = await Search("Elixir", new("us", 123, "Alliance"));
        Assert.Equal("US Elixir", Assert.Single(otherRegion.Rows).Name);

        await db.RecipeProfitCache.Where(row => row.Id == entry.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ViewKey, "previous-result-version"));
        Assert.Equal(output.Rows, (await Search("Tonic")).Rows);
        Assert.Equal(2, await db.RecipeProfitCache.CountAsync(row => row.Region == "eu" && row.HouseId == 123 && row.RecipeId == 100));
        await db.BattleNetItems.Where(row => row.Namespace == "static-forever-eu" && row.ItemId == 3)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.SellPriceCopper, 26L));
        Assert.Contains((await Search("Horde Drink")).Rows, row => row.Day == DayGroup.Weekend && row.Best.Profit == 1);
    }

    [Fact]
    public async Task DashboardRecipeSearchIncludesVendorGainsBreakEvenAndLosses()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedRecipeScreenerAsync(db);
        var pricing = new RecipeProfit(new FixedRecipeContexts(database), new ImportClock());
        var result = await pricing.SearchAsync(new("eu", 113, "Horde"), "vendor thread", Lookback.ThirtyDays,
            TimeZoneInfo.Utc, DayMode.All, default);
        Assert.Equal(new LocalWindow(new(2026, 4, 10), new(2026, 5, 9)), result.Window);
        Assert.Equal<(long Profit, decimal? Roi)>([(5L, 100m), (0L, 0m), (-2L, -40m)], result.Rows.OrderBy(row => row.RecipeId)
            .Select(row => (row.Best.Profit, row.Best.Roi)));
        Assert.All(result.Rows, row => Assert.True(row.Best.VendorOnly));
        Assert.Equal(3, await db.RecipeProfitCache.CountAsync());
    }

    [BrowserFact]
    public async Task BrowserSearchesAndSortsBothTablesAndRestoresRecipePreferences()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedRecipeScreenerAsync(db);
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"),
            tokenStatus: HttpStatusCode.ServiceUnavailable);
        var pendingQuery = Path.Combine(_storage.FullName, "recipe-query-pending");
        var gate = new ScreenerRecipeGate(pendingQuery);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider)
        {
            DbInterceptors = [gate]
        };
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await app.SeedSessionAsync(client);
        await RunBrowserCheckAsync(client, "recipeScreener.cjs", [pendingQuery]);
        Assert.True(gate.Canceled);
    }

    private static async Task SeedRecipeScreenerAsync(AppDbContext db)
    {
        db.AuctionHouses.AddRange(new AuctionHouse { Region = "eu", HouseId = 123 },
            new AuctionHouse { Region = "eu", HouseId = 113 }, new AuctionHouse { Region = "us", HouseId = 123 });
        var hordeOutput = CatalogItem(3, "Horde Drink", 7, 9);
        hordeOutput.SellPriceCopper = 10;
        var thread = CatalogItem(5, "Vendor Thread", 7, 9);
        thread.PurchasePriceCopper = 25;
        thread.PurchaseQuantity = 5;
        var vendorOutputs = new[] { (Id: 6, Price: 10), (Id: 7, Price: 5), (Id: 8, Price: 3) }
            .Select(row =>
            {
                var item = CatalogItem(row.Id, $"Weave {row.Id}", 7, 9);
                item.SellPriceCopper = row.Price;
                return item;
            }).ToArray();
        db.BattleNetItems.AddRange(CatalogItem(1, "Éarth Root %", 7, 9), CatalogItem(2, "Tonic", 7, 9), hordeOutput,
            CatalogItem(4, "Ignored Output", 7, 9), thread, CatalogItem(9, "Unpriced", 7, 9),
            CatalogItem(1, "US Root", 7, 9, "us"), CatalogItem(2, "US Tonic", 7, 9, "us"));
        db.BattleNetItems.AddRange(vendorOutputs);
        AddCraftingBranches(db, "eu", "Alchemy", (11, "Basics", [100, 101]), (12, "Shared", [100]));
        AddRecipe(db, "eu", 100, "Faction Elixir", CraftItem(1, Ingredient, null, .5m, 1.5m), CraftItem(4, Output, 1),
            CraftItem(2, AllianceOutput, 1), CraftItem(3, HordeOutput, 1));
        AddRecipe(db, "eu", 101, "Unpriced Elixir", CraftItem(1, Ingredient, 1), CraftItem(9, Output, 1));
        AddRecipe(db, "eu", 102, "Gain Weave", CraftItem(5, Ingredient, 1), CraftItem(6, Output, 1));
        AddRecipe(db, "eu", 103, "Even Weave", CraftItem(5, Ingredient, 1), CraftItem(7, Output, 1));
        AddRecipe(db, "eu", 104, "Loss Weave", CraftItem(5, Ingredient, 1), CraftItem(8, Output, 1));
        AddRecipe(db, "us", 100, "US Elixir", CraftItem(1, Ingredient, 1), CraftItem(2, Output, 1));
        db.BattleNetRecipes.Add(new BattleNetRecipe
        {
            Namespace = "static-forever-eu", Locale = "fr_FR", RecipeId = 100, Name = "French Elixir", DownloadedUtc = May(8),
            Items = [CraftItem(1, Ingredient, 1), new() { Position = 1, ItemId = 2, Kind = Output, Quantity = 1 }]
        });
        AddScreenerSnapshot(db, 1, May(8, 0), [Listing(1, 1, 1)], houseName: "Alliance");
        AddScreenerSnapshot(db, 2, May(8, 1), [Listing(1, 20, 1), Listing(2, 22, 1)], houseName: "Alliance");
        AddScreenerSnapshot(db, 3, May(8, 2), [Listing(1, 19, 1), Listing(2, 21, 1)], houseName: "Alliance");
        AddScreenerSnapshot(db, 4, May(8, 3), [Listing(1, 19, 1), Listing(2, 21, 1)], houseName: "Alliance");
        AddScreenerSnapshot(db, 5, May(8, 4), [Listing(2, 1000, 1)], houseName: "Alliance");
        AddScreenerSnapshot(db, 6, May(9, 1), [Listing(1, 25, 1), Listing(2, 30, 1)], houseName: "Alliance");
        AddScreenerSnapshot(db, 7, May(9, 23), [], houseName: "Alliance");
        AddScreenerSnapshot(db, 8, May(9, 23), [], houseId: 113);
        AddScreenerSnapshot(db, 9, May(8, 1), [Listing(1, 10, 1), Listing(2, 25, 1)], region: "us");
        await db.SaveChangesAsync();
    }

    private sealed class ScreenerRecipeGate(string pendingQuery) : DbCommandInterceptor
    {
        private int _reads;
        public bool Canceled { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("FROM \"RecipeProfitCache\"", StringComparison.Ordinal))
                return result;

            var read = Interlocked.Increment(ref _reads);
            if (read == 1)
            {
                try
                {
                    await File.WriteAllTextAsync(pendingQuery, "", cancellationToken);
                    await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    Canceled = true;
                    throw;
                }
            }
            if (read == 2)
                throw new InvalidOperationException("Synthetic recipe search failure");

            return result;
        }
    }
}
