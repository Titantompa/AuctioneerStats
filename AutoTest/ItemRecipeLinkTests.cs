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
    public async Task ItemRecipeLinksUseCompleteRegionalEstimatesForEachRole()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedItemRecipeLinksAsync(db);
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"),
            tokenStatus: HttpStatusCode.ServiceUnavailable);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);

        var unresolved = await client.GetStringAsync("/item/1?region=eu");
        Assert.Contains("Choose an auction house", unresolved);
        Assert.DoesNotContain("Related recipes", unresolved);
        var direct = await client.GetStringAsync("/item/2");
        Assert.Contains("Related recipes", direct);
        var recipe = await client.GetStringAsync("/recipe/100?region=eu&houseId=123");
        Assert.Contains("href=\"/item/1?region=eu&amp;houseId=123\"", recipe);
        Assert.Contains("href=\"/item/2?region=eu&amp;houseId=123\"", recipe);

        await using var scope = app.Services.CreateAsyncScope();
        var explorer = scope.ServiceProvider.GetRequiredService<CraftingExplorer>();
        var alliance = new HouseOption("eu", 123, "Alliance");
        Task<ItemRecipeLinks> Links(int itemId) => explorer.GetItemRecipeLinksAsync(alliance, itemId, default);

        var root = await Links(1);
        Assert.Equal(101, Assert.Single(root.ProducedBy).RecipeId);
        Assert.Equal([101, 102, 100], root.UsedIn.Select(link => link.RecipeId));
        Assert.Equal([AllianceOutput], root.UsedIn.Last().OutputKinds);

        var tonic = await Links(2);
        Assert.Equal([103, 102, 109, 111, 100], tonic.ProducedBy.Select(link => link.RecipeId));
        Assert.Equal([AllianceOutput, HordeOutput], Assert.Single(tonic.ProducedBy, link => link.RecipeId == 111).OutputKinds);
        Assert.Equal([AllianceOutput], tonic.ProducedBy.Last().OutputKinds);
        Assert.Equal(101, Assert.Single(tonic.UsedIn).RecipeId);
        Assert.Empty((await Links(3)).ProducedBy);
        Assert.Empty((await Links(4)).ProducedBy);
        Assert.Equal([103, 110, 107], (await Links(5)).UsedIn.Select(link => link.RecipeId));
        Assert.Equal([110, 107], (await Links(6)).ProducedBy.Select(link => link.RecipeId));
        Assert.Equal([109, 111], (await Links(9)).UsedIn.Select(link => link.RecipeId));

        var horde = await explorer.GetItemRecipeLinksAsync(new("eu", 113, "Horde"), 1, default);
        Assert.Empty(horde.ProducedBy);
        Assert.Empty(horde.UsedIn);
        var us = await explorer.GetItemRecipeLinksAsync(new("us", 123, "US Alliance"), 1, default);
        Assert.Equal("US Tonic", Assert.Single(us.UsedIn).Name);
        Assert.Empty(await db.RecipeProfitCache.ToListAsync());
        Assert.DoesNotContain(await db.ScreenerSlotStatCache.ToListAsync(), row => row.ItemId == 4);
    }

    [BrowserFact]
    public async Task BrowserLoadsItemRecipeLinksAndKeepsTheSelectedMarket()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedItemRecipeLinksAsync(db);
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"),
            tokenStatus: HttpStatusCode.ServiceUnavailable);
        var pendingQuery = Path.Combine(_storage.FullName, "item-recipe-query-pending");
        var gate = new ItemRecipeQueryGate(pendingQuery);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider)
        {
            DbInterceptors = [gate]
        };
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await app.SeedSessionAsync(client);
        await RunBrowserCheckAsync(client, "itemRecipeLinks.cjs", [pendingQuery]);
        Assert.True(gate.Canceled);
    }

    private static async Task SeedItemRecipeLinksAsync(AppDbContext db)
    {
        db.AuctionHouses.AddRange(new AuctionHouse { Region = "eu", HouseId = 123 },
            new AuctionHouse { Region = "eu", HouseId = 113 }, new AuctionHouse { Region = "us", HouseId = 123 });
        db.BattleNetItems.AddRange(CatalogItem(1, "Root", 7, 9), CatalogItem(2, "Alliance Tonic", 7, 9),
            CatalogItem(3, "Horde Tonic", 7, 9), CatalogItem(4, "Generic Tonic", 7, 9),
            CatalogItem(7, "Horde Herb", 7, 9), CatalogItem(8, "Unpriced", 7, 9),
            CatalogItem(1, "US Root", 7, 9, "us"), CatalogItem(6, "US Cloth", 7, 9, "us"),
            CatalogItem(1, "Racine", 7, 9, locale: "fr_FR"), CatalogItem(2, "Tonique", 7, 9, locale: "fr_FR"));
        foreach (var id in new[] { 5, 9 })
        {
            var input = CatalogItem(id, id == 5 ? "Vendor Thread" : "Root", 7, 9);
            input.PurchasePriceCopper = 100;
            input.PurchaseQuantity = 5;
            db.BattleNetItems.Add(input);
        }
        var cloth = CatalogItem(6, "Vendor Cloth", 7, 9);
        cloth.SellPriceCopper = 10;
        db.BattleNetItems.Add(cloth);
        AddCraftingBranches(db, "eu", "Alchemy", (11, "Basics", [100, 101]), (12, "Shared", [100]));
        AddRecipe(db, "eu", 100, "Zest", CraftItem(1, Ingredient, 1), CraftItem(1, Ingredient, 1),
            CraftItem(2, AllianceOutput, null, 1, 2), CraftItem(2, AllianceOutput, 1), CraftItem(3, HordeOutput, 1),
            CraftItem(4, Output, 1));
        AddRecipe(db, "eu", 101, "Blend", CraftItem(1, Ingredient, 1), CraftItem(2, Ingredient, 1), CraftItem(1, Output, 1));
        AddRecipe(db, "eu", 102, "Blend", CraftItem(1, Ingredient, 1), CraftItem(2, Output, 1));
        AddRecipe(db, "eu", 103, "apple", CraftItem(5, Ingredient, 1), CraftItem(2, Output, 1));
        AddRecipe(db, "eu", 104, "Wrong house price", CraftItem(7, Ingredient, 1), CraftItem(2, Output, 1));
        AddRecipe(db, "eu", 105, "Missing metadata", CraftItem(1, Ingredient, 1), CraftItem(99, Output, 1));
        AddRecipe(db, "eu", 106, "Bad quantity", CraftItem(1, Ingredient, 0), CraftItem(2, Output, 1));
        AddRecipe(db, "eu", 107, "Vendor loss", CraftItem(5, Ingredient, 1), CraftItem(6, Output, 1));
        AddRecipe(db, "eu", 108, "Incomplete output", CraftItem(1, Ingredient, 1), CraftItem(2, Output, 1),
            CraftItem(8, Output, 1));
        AddRecipe(db, "eu", 109, "Exact match", CraftItem(9, Ingredient, 1), CraftItem(2, Output, 1));
        AddRecipe(db, "eu", 110, "Vendor break-even", CraftItem(5, Ingredient, 1), CraftItem(6, Output, 2));
        AddRecipe(db, "eu", 111, "Shared faction output", CraftItem(9, Ingredient, 1), CraftItem(2, AllianceOutput, 1),
            CraftItem(2, HordeOutput, 1));
        AddRecipe(db, "us", 100, "US Tonic", CraftItem(1, Ingredient, 1), CraftItem(6, Output, 1));
        db.BattleNetRecipes.Add(new BattleNetRecipe
        {
            Namespace = "static-forever-eu", Locale = "fr_FR", RecipeId = 100, Name = "Tonique", DownloadedUtc = May(8),
            Items = [CraftItem(1, Ingredient, 1), new() { Position = 1, ItemId = 2, Kind = Output, Quantity = 1 }]
        });
        AddScreenerSnapshot(db, 1, May(8, 3), [Listing(1, 25, 2), Listing(4, 20, 1)], houseName: "Alliance");
        AddScreenerSnapshot(db, 2, May(9, 7), [Listing(2, 10, 4)], houseName: "Alliance");
        AddScreenerSnapshot(db, 3, May(9, 1), [Listing(1, 50, 1), Listing(7, 10, 1)], houseId: 113, houseName: "Horde");
        AddScreenerSnapshot(db, 4, May(9, 2), [Listing(1, 10, 1), Listing(6, 20, 1)], region: "us");
        await db.SaveChangesAsync();
    }

    private sealed class ItemRecipeQueryGate(string pendingQuery) : DbCommandInterceptor
    {
        private int _reads;
        public bool Canceled { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("FROM \"BattleNetRecipes\"", StringComparison.Ordinal))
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
                throw new InvalidOperationException("Synthetic item recipe lookup failure");

            return result;
        }
    }
}
