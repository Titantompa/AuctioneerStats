using System.Globalization;
using Core.Data.Entities;

namespace WoWAHStats.Services;

public readonly record struct VendorPrices(decimal? Purchase, decimal? Sell)
{
    public static VendorPrices From(BattleNetItem item) =>
        From(item.PurchasePriceCopper, item.PurchaseQuantity, item.SellPriceCopper);

    public static VendorPrices From(long? purchase, long? quantity, long? sell) => new(
        purchase is > 0 && quantity is > 0 ? (decimal)purchase.Value / quantity.Value : null,
        sell is > 0 ? sell : null);
}

internal static class RecipePricing
{
    public const decimal AuctionProceeds = 0.95m;

    public static bool Complete(BattleNetRecipe recipe) =>
        recipe.Items.Any(i => i.Kind == BattleNetRecipeItemKind.Ingredient)
        && recipe.Items.Any(i => i.Kind != BattleNetRecipeItemKind.Ingredient)
        && recipe.Items.All(i => i.ItemId > 0 && i.Quantity is not <= 0 && i.MinimumQuantity is not <= 0
            && i.MaximumQuantity is not <= 0 && (i.Quantity.HasValue
                || (i.MinimumQuantity.HasValue && i.MaximumQuantity.HasValue && i.MinimumQuantity <= i.MaximumQuantity)));

    public static IEnumerable<BattleNetRecipeItem> Ingredients(BattleNetRecipe recipe) =>
        recipe.Items.Where(item => item.Kind == BattleNetRecipeItemKind.Ingredient);

    public static IGrouping<BattleNetRecipeItemKind, BattleNetRecipeItem>[] Outputs(BattleNetRecipe recipe)
    {
        var factionSpecific = recipe.Items.Any(item =>
            item.Kind is BattleNetRecipeItemKind.AllianceOutput or BattleNetRecipeItemKind.HordeOutput);
        return recipe.Items.Where(item => factionSpecific
                ? item.Kind is BattleNetRecipeItemKind.AllianceOutput or BattleNetRecipeItemKind.HordeOutput
                : item.Kind == BattleNetRecipeItemKind.Output)
            .GroupBy(item => item.Kind).ToArray();
    }

    public static decimal Quantity(BattleNetRecipeItem item) =>
        item.Quantity ?? (item.MinimumQuantity!.Value + item.MaximumQuantity!.Value) / 2;

    public static decimal? Total(IEnumerable<BattleNetRecipeItem> items, Func<int, decimal?> unitPrice)
    {
        decimal? total = 0;
        foreach (var item in items)
            total += Quantity(item) * unitPrice(item.ItemId);
        return total;
    }

    public static bool UseAuction(decimal? auction, decimal? vendor) =>
        auction.HasValue && (!vendor.HasValue || auction > vendor);

    public static decimal? NetOutput(decimal? auctionP5, decimal? vendor)
    {
        var auction = auctionP5 * AuctionProceeds;
        return UseAuction(auction, vendor) ? auction : vendor;
    }

    public static long? WholeCopper(decimal? value) => value.HasValue
        ? (long)(value < 0 ? decimal.Floor(value.Value) : decimal.Ceiling(value.Value)) : null;

    public static string VolumeText(decimal? volume) => volume.HasValue
        ? decimal.Round(volume.Value, 0, MidpointRounding.ToEven).ToString("N0", CultureInfo.InvariantCulture)
        : "Unavailable";

    public static string ItemRole(BattleNetRecipeItemKind kind) => kind switch
    {
        BattleNetRecipeItemKind.Ingredient => "Ingredient",
        BattleNetRecipeItemKind.AllianceOutput => "Alliance output",
        BattleNetRecipeItemKind.HordeOutput => "Horde output",
        _ => "Output"
    };

    public static string QuantityText(BattleNetRecipeItem item)
    {
        static string Format(decimal quantity) => quantity.ToString("G29", CultureInfo.InvariantCulture);

        var range = item.MinimumQuantity is decimal low && item.MaximumQuantity is decimal high
            ? $"{Format(low)}–{Format(high)}" : null;
        return item.Quantity is decimal fixedQuantity
            ? Format(fixedQuantity) + (range is null ? "" : $" (range {range})") : range!;
    }
}
