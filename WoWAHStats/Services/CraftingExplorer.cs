using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

public sealed record CraftingMarket(CraftingProfession[] Professions, IReadOnlyDictionary<int, CraftingItem> Items);
public sealed record CraftingProfession(int Id, string Name, CraftingSkillTier[] Tiers);
public sealed record CraftingSkillTier(int Id, string Name, BattleNetRecipe[] Recipes);
public sealed record CraftingItem(string Name, string Quality, string? IconUrl);

public sealed record CraftingEstimate(BattleNetRecipeItemKind OutputKind, CraftingAmounts Amounts,
    decimal AverageAvailableVolume, bool UsesMidpoint);

public sealed record CraftingAmounts(decimal Cost, decimal Revenue)
{
    public decimal Profit => Revenue - Cost;
    public decimal RoiPercentage => Profit / Cost * 100;
}

public sealed class CraftingExplorer(IDbContextFactory<AppDbContext> contexts, IArbitrageAnalyticsService analytics)
{
    public async Task<CraftingMarket> GetMarketAsync(HouseOption house, CancellationToken token)
    {
        await using var db = await contexts.CreateDbContextAsync(token);
        var ns = ItemCatalog.NamespacePrefix + house.Region;
        const string locale = ItemCatalog.Locale;
        var catalogItemIds = db.BattleNetRecipeItems.Where(item => item.Namespace == ns && item.Locale == locale)
            .Select(item => item.ItemId);
        var observed = db.CommoditySnapshots.Where(s => s.Region == house.Region && s.HouseId == house.HouseId)
            .SelectMany(s => s.Observations).Where(o => o.UnitPriceCopper > 0 && o.Quantity > 0)
            .Select(o => o.ItemId);
        var items = db.BattleNetItems.AsNoTracking().Where(i => i.Namespace == ns && i.Locale == locale
            && catalogItemIds.Contains(i.ItemId) && observed.Contains(i.ItemId));
        var display = await ItemCatalog.WithDisplayData(db, items).ToDictionaryAsync(d => d.Item.ItemId,
            d => new CraftingItem(d.Item.Name, d.Item.Quality, d.IconUrl), token);
        var availableIds = display.Keys.ToArray();

        var recipes = (await db.BattleNetRecipes.AsNoTracking()
            .Where(r => r.Namespace == ns && r.Locale == locale && r.Items.All(item => availableIds.Contains(item.ItemId)))
            .Include(r => r.Items.OrderBy(item => item.Position))
            .ToListAsync(token)).Where(Complete).ToDictionary(recipe => recipe.RecipeId);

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
            select new { profession.ProfessionId, ProfessionName = profession.Name, tier.SkillTierId,
                TierName = tier.Name, member.RecipeId }).ToListAsync(token);

        var byName = StringComparer.OrdinalIgnoreCase;
        var professions = branches.GroupBy(row => (Id: row.ProfessionId, Name: row.ProfessionName))
            .OrderBy(group => group.Key.Name, byName).ThenBy(group => group.Key.Id)
            .Select(group => new CraftingProfession(group.Key.Id, group.Key.Name, group
                .GroupBy(row => (Id: row.SkillTierId, Name: row.TierName))
                .OrderBy(tier => tier.Key.Name, byName).ThenBy(tier => tier.Key.Id)
                .Select(tier => new CraftingSkillTier(tier.Key.Id, tier.Key.Name, tier
                    .Select(row => recipes[row.RecipeId]).OrderBy(r => r.Name, byName)
                    .ThenBy(r => r.RecipeId).ToArray())).ToArray())).ToArray();

        return new CraftingMarket(professions, display);
    }

    public async Task<IReadOnlyDictionary<int, CraftingEstimate[]>> GetEstimatesAsync(HouseOption house,
        CraftingSkillTier tier, CancellationToken token)
    {
        var itemIds = tier.Recipes.SelectMany(recipe => recipe.Items).Select(item => item.ItemId).Distinct().ToArray();
        var stats = await analytics.GetCraftingItemStatsAsync(house.Region, house.HouseId, itemIds, token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var ns = ItemCatalog.NamespacePrefix + house.Region;
        var knownIds = await db.BattleNetItems.Where(i => i.Namespace == ns && i.Locale == ItemCatalog.Locale
                && itemIds.Contains(i.ItemId)).Select(i => i.ItemId).ToHashSetAsync(token);
        return tier.Recipes.Where(recipe => recipe.Items.All(item => knownIds.Contains(item.ItemId)))
            .Select(recipe => (recipe.RecipeId, Estimates: Estimate(recipe, stats)))
            .Where(result => result.Estimates.Length > 0)
            .ToDictionary(result => result.RecipeId, result => result.Estimates);
    }

    public static CraftingEstimate[] Estimate(BattleNetRecipe recipe, IReadOnlyDictionary<int, CraftingItemStats> stats)
    {
        if (recipe.Items.Any(item => !stats.TryGetValue(item.ItemId, out var itemStats) || itemStats.UnitPriceCopper <= 0))
            return [];

        var ingredients = recipe.Items.Where(item => item.Kind == BattleNetRecipeItemKind.Ingredient).ToArray();
        var cost = Total(ingredients, stats);
        var rangedIngredients = ingredients.Any(item => item.Quantity is null);
        var outputs = recipe.Items.Where(item => item.Kind != BattleNetRecipeItemKind.Ingredient);
        if (outputs.Any(item => item.Kind != BattleNetRecipeItemKind.Output))
            outputs = outputs.Where(item => item.Kind != BattleNetRecipeItemKind.Output);

        return outputs.GroupBy(item => item.Kind).Select(group =>
        {
            var amounts = new CraftingAmounts(cost, Total(group, stats) * 0.95m);
            var volume = group.Select(item => item.ItemId).Distinct().Sum(itemId => stats[itemId].AverageListedUnits);
            return new CraftingEstimate(group.Key, amounts, volume,
                rangedIngredients || group.Any(item => item.Quantity is null));
        }).ToArray();
    }

    private static decimal Total(IEnumerable<BattleNetRecipeItem> items, IReadOnlyDictionary<int, CraftingItemStats> stats)
    {
        decimal total = 0;
        foreach (var item in items)
        {
            var quantity = item.Quantity ?? (item.MinimumQuantity!.Value + item.MaximumQuantity!.Value) / 2;
            total += quantity * stats[item.ItemId].UnitPriceCopper;
        }
        return total;
    }

    private static bool Complete(BattleNetRecipe recipe) =>
        recipe.Items.Any(i => i.Kind == BattleNetRecipeItemKind.Ingredient)
        && recipe.Items.Any(i => i.Kind != BattleNetRecipeItemKind.Ingredient)
        && recipe.Items.All(i => i.ItemId > 0 && i.Quantity is not <= 0 && i.MinimumQuantity is not <= 0
            && i.MaximumQuantity is not <= 0 && (i.Quantity.HasValue
                || (i.MinimumQuantity.HasValue && i.MaximumQuantity.HasValue && i.MinimumQuantity <= i.MaximumQuantity)));
}
