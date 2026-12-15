using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

public sealed record RecipeMarket(string Region, HouseOption? House)
{
    public string Key => House?.Key ?? Region;
    public string Label => House?.Label ?? $"{Region.ToUpperInvariant()} (vendor estimates)";
    public string RecipeUrl(int id) => $"/recipe/{id}?region={Uri.EscapeDataString(Region)}"
        + (House is { } house ? $"&houseId={house.HouseId}" : "");
}

public sealed record RecipePageData(RecipeMarket[] Markets, RecipeMarket? Selected, BattleNetRecipe? Recipe,
    IReadOnlyDictionary<int, CraftingItem> Items);

public sealed class RecipeCatalog(IDbContextFactory<AppDbContext> contexts, AuctionBrowser browser)
{
    public async Task<RecipeMarket[]> GetMarketsAsync(CancellationToken token)
    {
        var houses = await browser.GetHousesAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var namespaces = await CompleteRecipes(db).Select(recipe => recipe.Namespace).Distinct().ToListAsync(token);
        return Markets(houses, namespaces, includeAllHouses: true);
    }

    public async Task<RecipePageData?> GetRecipeAsync(int recipeId, string? region, int? houseId,
        CancellationToken token)
    {
        var houses = await browser.GetHousesAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var recipes = (await CompleteRecipes(db).Where(recipe => recipe.RecipeId == recipeId)
                .Include(recipe => recipe.Items.OrderBy(item => item.Position)).ToListAsync(token))
            .Where(RecipePricing.Complete).ToDictionary(recipe => recipe.Namespace);
        var markets = Markets(houses, recipes.Keys, includeAllHouses: false);
        region = region?.ToLowerInvariant();
        var matching = markets.Where(market => (region is null || market.Region == region)
            && (!houseId.HasValue || market.House?.HouseId == houseId)).ToArray();
        if (matching.Length == 0)
            return null;
        if (houseId.HasValue && matching.Length > 1)
            return new(matching, null, null, new Dictionary<int, CraftingItem>());

        var selected = matching[0];
        var recipe = recipes[ItemCatalog.NamespacePrefix + selected.Region];
        var itemIds = recipe.Items.Select(item => item.ItemId).Distinct().ToArray();
        var items = await ReadItemsAsync(db, selected, db.BattleNetItems.Where(item => itemIds.Contains(item.ItemId)), token);
        return itemIds.All(items.ContainsKey) ? new(markets, selected, recipe, items) : null;
    }

    internal static IQueryable<BattleNetRecipe> CompleteRecipes(AppDbContext db) =>
        db.BattleNetRecipes.AsNoTracking().Where(recipe => recipe.Locale == ItemCatalog.Locale
            && recipe.Namespace.StartsWith(ItemCatalog.NamespacePrefix)
            && recipe.Items.Any(item => item.Kind == BattleNetRecipeItemKind.Ingredient)
            && recipe.Items.Any(item => item.Kind != BattleNetRecipeItemKind.Ingredient)
            && recipe.Items.All(row => db.BattleNetItems.Any(item => item.ItemId == row.ItemId
                && item.Namespace == row.Namespace && item.Locale == row.Locale)));

    internal static async Task<Dictionary<int, CraftingItem>> ReadItemsAsync(AppDbContext db, RecipeMarket market,
        IQueryable<BattleNetItem> items, CancellationToken token)
    {
        var region = market.Region;
        var ns = ItemCatalog.NamespacePrefix + region;
        var houseId = market.House?.HouseId;
        var observations = db.CommoditySnapshots.Where(scan => scan.Region == region && scan.HouseId == houseId)
            .SelectMany(scan => scan.Observations);
        var observed = observations.Select(level => level.ItemId);
        var eligible = observations.Where(level => level.Quantity > 0 && level.UnitPriceCopper > 0)
            .Select(level => level.ItemId);
        var rows = await ItemCatalog.WithDisplayData(db, items.AsNoTracking()
                .Where(item => item.Namespace == ns && item.Locale == ItemCatalog.Locale))
            .Select(display => new
            {
                display.Item, display.IconUrl,
                Observed = houseId.HasValue && observed.Contains(display.Item.ItemId),
                Eligible = houseId.HasValue && eligible.Contains(display.Item.ItemId)
            }).ToListAsync(token);
        return rows.ToDictionary(row => row.Item.ItemId, row => new CraftingItem(row.Item.Name, row.Item.Quality,
            row.IconUrl, VendorPrices.From(row.Item), row.Observed, row.Eligible));
    }

    private static RecipeMarket[] Markets(HouseOption[] houses, IEnumerable<string> namespaces, bool includeAllHouses)
    {
        var regions = namespaces.Select(value => value[ItemCatalog.NamespacePrefix.Length..]).ToHashSet();
        return houses.Where(house => includeAllHouses || regions.Contains(house.Region))
            .Select(house => new RecipeMarket(house.Region, house))
            .Concat(regions.Where(region => houses.All(house => house.Region != region)).Order(StringComparer.Ordinal)
                .Select(region => new RecipeMarket(region, null))).ToArray();
    }
}
