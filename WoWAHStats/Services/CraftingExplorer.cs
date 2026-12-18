using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

public sealed record CraftingMarket(CraftingProfession[] Professions);
public sealed record CraftingProfession(int Id, string Name, BattleNetRecipe[] Recipes);
public sealed record CraftingItem(string Name, string Quality, string? IconUrl, VendorPrices Vendor,
    bool HasItemPage, bool HasAuctionPrice);
public sealed record CraftingRecipeDetails(IReadOnlyDictionary<int, CraftingItem> Items,
    IReadOnlyDictionary<int, CraftingItemStats> ItemStats);
public sealed record ItemRecipeLink(int RecipeId, string Name, BattleNetRecipeItemKind[] OutputKinds);
public sealed record ItemRecipeLinks(IReadOnlyList<ItemRecipeLink> ProducedBy, IReadOnlyList<ItemRecipeLink> UsedIn);

public sealed record CraftingEstimate(BattleNetRecipeItemKind OutputKind, CraftingAmounts Amounts,
    decimal? AverageAvailableVolume, bool UsesMidpoint);

public sealed record CraftingAmounts(decimal Cost, decimal Revenue)
{
    public decimal Profit => Revenue - Cost;
    public decimal RoiPercentage => Profit / Cost * 100;
}

public sealed class CraftingExplorer(IDbContextFactory<AppDbContext> contexts, IArbitrageAnalyticsService analytics)
{
    public Task<CraftingMarket> GetMarketAsync(HouseOption house, CancellationToken token) =>
        GetMarketAsync(new RecipeMarket(house.Region, house), token);

    public async Task<CraftingMarket> GetMarketAsync(RecipeMarket market, CancellationToken token)
    {
        await using var db = await contexts.CreateDbContextAsync(token);
        var ns = ItemCatalog.NamespacePrefix + market.Region;
        const string locale = ItemCatalog.Locale;
        var catalogItemIds = db.BattleNetRecipeItems.Where(item => item.Namespace == ns && item.Locale == locale)
            .Select(item => item.ItemId);
        var houseId = market.House?.HouseId;
        var eligible = db.CommoditySnapshots.Where(scan => scan.Region == market.Region && scan.HouseId == houseId)
            .SelectMany(scan => scan.Observations).Where(row => row.Quantity > 0 && row.UnitPriceCopper > 0)
            .Select(row => row.ItemId);
        var availability = await db.BattleNetItems.AsNoTracking()
            .Where(item => item.Namespace == ns && item.Locale == locale && catalogItemIds.Contains(item.ItemId))
            .Select(item => new
            {
                item.ItemId,
                Vendor = VendorPrices.From(item.PurchasePriceCopper, item.PurchaseQuantity, item.SellPriceCopper),
                HasAuctionPrice = houseId.HasValue && eligible.Contains(item.ItemId)
            }).ToDictionaryAsync(item => item.ItemId, item => (item.Vendor, item.HasAuctionPrice), token);

        var recipes = (await RecipeCatalog.CompleteRecipes(db).Where(r => r.Namespace == ns)
            .Include(r => r.Items.OrderBy(item => item.Position))
            .ToListAsync(token)).Where(recipe => RecipePricing.Complete(recipe) && recipe.Items.All(item =>
                availability.ContainsKey(item.ItemId)) && HasPrices(recipe, availability))
            .ToDictionary(recipe => recipe.RecipeId);

        var recipeIds = recipes.Keys.ToArray();
        var branches = await (
            from member in db.BattleNetSkillTierRecipes
            join tier in db.BattleNetSkillTiers
                on new { member.Namespace, member.Locale, member.ProfessionId, member.SkillTierId }
                equals new { tier.Namespace, tier.Locale, tier.ProfessionId, tier.SkillTierId }
            join profession in db.BattleNetProfessions
                on new { tier.Namespace, tier.Locale, tier.ProfessionId }
                equals new { profession.Namespace, profession.Locale, profession.ProfessionId }
            where member.Namespace == ns && member.Locale == locale && recipeIds.Contains(member.RecipeId)
            select new { profession.ProfessionId, ProfessionName = profession.Name, member.RecipeId })
            .Distinct().ToListAsync(token);

        var byName = StringComparer.OrdinalIgnoreCase;
        var professions = branches.GroupBy(row => (Id: row.ProfessionId, Name: row.ProfessionName))
            .OrderBy(group => group.Key.Name, byName).ThenBy(group => group.Key.Id)
            .Select(group => new CraftingProfession(group.Key.Id, group.Key.Name, group
                .Select(row => recipes[row.RecipeId]).OrderBy(r => r.Name, byName)
                .ThenBy(r => r.RecipeId).ToArray())).ToArray();

        return new CraftingMarket(professions);
    }

    public Task<Dictionary<int, CraftingEstimate[]>> GetEstimatesAsync(HouseOption house,
        CraftingProfession profession, CancellationToken token) =>
        GetEstimatesAsync(new RecipeMarket(house.Region, house), profession, token);

    public Task<Dictionary<int, CraftingEstimate[]>> GetEstimatesAsync(RecipeMarket market,
        CraftingProfession profession, CancellationToken token) =>
        GetEstimatesAsync(market, profession.Recipes, includeVolume: true, token);

    public async Task<ItemRecipeLinks> GetItemRecipeLinksAsync(HouseOption house, int itemId, CancellationToken token)
    {
        var ns = ItemCatalog.NamespacePrefix + house.Region;
        await using var db = await contexts.CreateDbContextAsync(token);
        var matchingIds = db.BattleNetRecipeItems.Where(item => item.Namespace == ns && item.Locale == ItemCatalog.Locale
            && item.ItemId == itemId).Select(item => item.RecipeId);
        var recipes = (await RecipeCatalog.CompleteRecipes(db)
                .Where(recipe => recipe.Namespace == ns && matchingIds.Contains(recipe.RecipeId))
                .Include(recipe => recipe.Items).ToListAsync(token))
            .Where(RecipePricing.Complete)
            .Where(recipe => RecipePricing.Ingredients(recipe).Any(item => item.ItemId == itemId)
                || RecipePricing.Outputs(recipe).Any(group => group.Any(item => item.ItemId == itemId)))
            .OrderBy(recipe => recipe.Name, StringComparer.OrdinalIgnoreCase).ThenBy(recipe => recipe.RecipeId)
            .ToArray();
        if (recipes.Length == 0)
            return new([], []);

        var estimates = await GetEstimatesAsync(new RecipeMarket(house.Region, house), recipes, includeVolume: false, token);
        var producedBy = new List<ItemRecipeLink>();
        var usedIn = new List<ItemRecipeLink>();
        foreach (var recipe in recipes)
        {
            token.ThrowIfCancellationRequested();
            if (!estimates.TryGetValue(recipe.RecipeId, out var priced))
                continue;

            var pricedKinds = priced.Select(estimate => estimate.OutputKind).Order().ToArray();
            var producingKinds = RecipePricing.Outputs(recipe)
                .Where(group => pricedKinds.Contains(group.Key) && group.Any(item => item.ItemId == itemId))
                .Select(group => group.Key).Order().ToArray();
            if (producingKinds.Length > 0)
                producedBy.Add(new(recipe.RecipeId, recipe.Name, producingKinds));
            if (RecipePricing.Ingredients(recipe).Any(item => item.ItemId == itemId))
                usedIn.Add(new(recipe.RecipeId, recipe.Name, pricedKinds));
        }

        return new(producedBy, usedIn);
    }

    private async Task<Dictionary<int, CraftingEstimate[]>> GetEstimatesAsync(RecipeMarket market,
        BattleNetRecipe[] recipes, bool includeVolume, CancellationToken token)
    {
        var itemIds = recipes.SelectMany(recipe => recipe.Items).Select(item => item.ItemId).Distinct().ToArray();
        var outputIds = recipes.SelectMany(RecipePricing.Outputs).SelectMany(group => group)
            .Select(item => item.ItemId).ToHashSet();
        var pricedIds = recipes.SelectMany(RecipePricing.Ingredients).Select(item => item.ItemId).Union(outputIds).ToArray();
        var stats = market.House is { } house
            ? await analytics.GetCraftingItemStatsAsync(house.Region, house.HouseId, pricedIds, token,
                includeVolume ? outputIds : new HashSet<int>())
            : new Dictionary<int, CraftingItemStats>();
        await using var db = await contexts.CreateDbContextAsync(token);
        var ns = ItemCatalog.NamespacePrefix + market.Region;
        var vendors = await db.BattleNetItems.AsNoTracking()
            .Where(item => item.Namespace == ns && item.Locale == ItemCatalog.Locale && itemIds.Contains(item.ItemId))
            .Select(item => new
            {
                item.ItemId,
                Vendor = VendorPrices.From(item.PurchasePriceCopper, item.PurchaseQuantity, item.SellPriceCopper)
            }).ToDictionaryAsync(item => item.ItemId, item => item.Vendor, token);
        return recipes.Where(recipe => recipe.Items.All(item => vendors.ContainsKey(item.ItemId)))
            .Select(recipe => (recipe.RecipeId, Estimates: Estimate(recipe, stats, vendors, includeVolume)))
            .Where(result => result.Estimates.Length > 0)
            .ToDictionary(result => result.RecipeId, result => result.Estimates);
    }

    public async Task<CraftingRecipeDetails> GetDetailsAsync(RecipeMarket market, BattleNetRecipe recipe,
        CancellationToken token)
    {
        var itemIds = recipe.Items.Select(item => item.ItemId).Distinct().ToArray();
        await using var db = await contexts.CreateDbContextAsync(token);
        var items = await RecipeCatalog.ReadItemsAsync(db, market,
            db.BattleNetItems.Where(item => itemIds.Contains(item.ItemId)), token);
        if (items.Count != itemIds.Length)
            throw new InvalidOperationException($"Item metadata is missing for recipe {recipe.RecipeId}.");

        var stats = market.House is { } house
            ? await analytics.GetCraftingItemStatsAsync(house.Region, house.HouseId, itemIds, token)
            : new Dictionary<int, CraftingItemStats>();
        return new CraftingRecipeDetails(items, stats);
    }

    public static CraftingEstimate[] Estimate(BattleNetRecipe recipe, IReadOnlyDictionary<int, CraftingItemStats> stats,
        IReadOnlyDictionary<int, VendorPrices>? vendors = null, bool includeVolume = true)
    {
        decimal? Auction(int id) => stats.TryGetValue(id, out var item) && item.UnitPriceCopper > 0
            ? item.UnitPriceCopper : null;
        VendorPrices Vendor(int id) => vendors?.GetValueOrDefault(id) ?? default;
        var ingredients = RecipePricing.Ingredients(recipe).ToArray();
        if (RecipePricing.Total(ingredients, id => Auction(id) ?? Vendor(id).Purchase) is not { } cost)
            return [];

        var estimates = new List<CraftingEstimate>();
        foreach (var group in RecipePricing.Outputs(recipe))
        {
            if (RecipePricing.Total(group, id => RecipePricing.NetOutput(Auction(id), Vendor(id).Sell)) is not { } revenue)
                continue;
            var soldAtAuction = includeVolume
                ? group.Select(item => item.ItemId).Distinct().Where(id =>
                    RecipePricing.UseAuction(Auction(id) * RecipePricing.AuctionProceeds, Vendor(id).Sell)).ToArray()
                : [];
            estimates.Add(new(group.Key, new(cost, revenue),
                soldAtAuction.Length == 0 ? null : soldAtAuction.Sum(id => stats[id].AverageListedUnits!.Value),
                ingredients.Concat(group).Any(item => item.Quantity is null)));
        }
        return estimates.ToArray();
    }

    private static bool HasPrices(BattleNetRecipe recipe,
        Dictionary<int, (VendorPrices Vendor, bool HasAuctionPrice)> items) =>
        RecipePricing.Ingredients(recipe).All(row => items[row.ItemId].HasAuctionPrice
            || items[row.ItemId].Vendor.Purchase.HasValue)
        && RecipePricing.Outputs(recipe).Any(group => group.All(row => items[row.ItemId].HasAuctionPrice
            || items[row.ItemId].Vendor.Sell.HasValue));
}
