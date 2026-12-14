using System.Text.Json;
using Core.Data.Entities;

namespace Importer;

public sealed partial class BattleNetAuctionWorker
{
    private static BattleNetDiscoveredSkillTier[] SelectedTiers(BattleNetProfession profession)
    {
        var forever = profession.SkillTiers.Where(tier => tier.Name.StartsWith("Forever ", StringComparison.Ordinal)).ToArray();
        return forever.Length > 0
            ? forever
            : profession.SkillTiers.Where(tier => tier.Name.StartsWith("Classic ", StringComparison.Ordinal)).ToArray();
    }

    private static BattleNetProfessionIndex ReadProfessionIndex(JsonElement body) => new()
    {
        ProfessionIds = Entries(body, "professions").Select(entry => CraftingId(entry)).Distinct().ToArray()
    };

    private static BattleNetProfession ReadProfession(JsonElement body, int professionId)
    {
        CheckCraftingId(body, professionId);
        return new BattleNetProfession
        {
            ProfessionId = professionId,
            Name = Text(body, "name"),
            SkillTiers = Entries(body, "skill_tiers").Select(tier => new BattleNetDiscoveredSkillTier
            {
                SkillTierId = CraftingId(tier),
                Name = Text(tier, "name")
            }).DistinctBy(tier => tier.SkillTierId).ToList()
        };
    }

    private static BattleNetSkillTier ReadSkillTier(JsonElement body, int professionId, int skillTierId)
    {
        CheckCraftingId(body, skillTierId);
        return new BattleNetSkillTier
        {
            ProfessionId = professionId,
            SkillTierId = skillTierId,
            Name = Text(body, "name"),
            Recipes = Entries(body, "categories").SelectMany(category => Entries(category, "recipes").ToArray())
                .Select(recipe => CraftingId(recipe)).Distinct()
                .Select(id => new BattleNetSkillTierRecipe { RecipeId = id }).ToList()
        };
    }

    private static BattleNetRecipe? ReadRecipe(JsonElement body, int recipeId)
    {
        CheckCraftingId(body, recipeId);
        var recipe = new BattleNetRecipe { RecipeId = recipeId, Name = Text(body, "name") };
        if (!body.TryGetProperty("reagents", out var reagents) || reagents.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var reagent in reagents.EnumerateArray())
        {
            if (!TryAddRecipeItem(recipe, reagent, "reagent", "quantity", BattleNetRecipeItemKind.Ingredient))
                return null;
        }

        foreach (var (field, kind) in RecipeOutputFields)
        {
            if (body.TryGetProperty(field, out var output) && output.ValueKind != JsonValueKind.Null
                && !TryAddRecipeItem(recipe, body, field, "crafted_quantity", kind))
                return null;
        }

        return recipe.Items.Count > reagents.GetArrayLength() ? recipe : null;
    }

    private static readonly (string Field, BattleNetRecipeItemKind Kind)[] RecipeOutputFields =
    [
        ("crafted_item", BattleNetRecipeItemKind.Output),
        ("alliance_crafted_item", BattleNetRecipeItemKind.AllianceOutput),
        ("horde_crafted_item", BattleNetRecipeItemKind.HordeOutput)
    ];

    private static bool TryAddRecipeItem(
        BattleNetRecipe recipe, JsonElement source, string itemField, string quantityField, BattleNetRecipeItemKind kind)
    {
        if (source.ValueKind != JsonValueKind.Object
            || !source.TryGetProperty(itemField, out var item) || item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number
            || !id.TryGetInt32(out var itemId) || itemId <= 0
            || !source.TryGetProperty(quantityField, out var quantity))
            return false;

        var row = new BattleNetRecipeItem { ItemId = itemId, Position = recipe.Items.Count, Kind = kind };
        if (quantity.ValueKind == JsonValueKind.Number && quantity.TryGetDecimal(out var fixedQuantity) && fixedQuantity >= 0)
        {
            row.Quantity = fixedQuantity;
        }
        else if (quantity.ValueKind == JsonValueKind.Object)
        {
            row.Quantity = ReadQuantity(quantity, "value");
            row.MinimumQuantity = ReadQuantity(quantity, "minimum");
            row.MaximumQuantity = ReadQuantity(quantity, "maximum");
        }

        if (row.Quantity is null && (row.MinimumQuantity is null || row.MaximumQuantity is null
            || row.MinimumQuantity > row.MaximumQuantity))
            return false;

        recipe.Items.Add(row);
        return true;
    }

    private static decimal? ReadQuantity(JsonElement source, string field) =>
        source.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetDecimal(out var amount) && amount >= 0 ? amount : null;

    private static int CraftingId(JsonElement body)
    {
        var id = Number(body, "id");
        return id > 0 ? id : throw new JsonException("Invalid Battle.net crafting catalog ID.");
    }

    private static void CheckCraftingId(JsonElement body, int id)
    {
        if (CraftingId(body) != id)
            throw new JsonException($"Battle.net crafting response did not match the requested ID {id}.");
    }
}
