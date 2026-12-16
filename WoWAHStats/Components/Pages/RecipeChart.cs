using System.Globalization;
using Core.Data.Entities;
using WoWAHStats.Services;

namespace WoWAHStats.Components.Pages;

public sealed record ChartAxis(decimal Lower, decimal Upper)
{
    public decimal Y(decimal value) => (Upper - value) / (Upper - Lower) * 100;
    public decimal At(int tick, int intervals) => Upper - (Upper - Lower) * tick / intervals;

    internal static ChartAxis Cover(decimal lower, decimal upper) =>
        lower < upper ? new(lower, upper) : new(lower - 1, upper + 1);
}

public sealed record RecipeChartSeries(string Label, string Color, decimal?[] Values, decimal? Vendor = null)
{
    internal IntradayCurve Curve { get; } = IntradayCurve.Create(Values);
    internal string LegendLabel => $"{Label} (vendor purchase)";
}

public sealed record RecipeChartGroup(RecipeChartSeries[] Prices, decimal? VendorSellPrice, decimal?[] Roi)
{
    internal IntradayCurve RoiCurve { get; } = IntradayCurve.Create(Roi, smooth: false);
}

public sealed record RecipeChart(string Label, string OutputName, string OutputColor, IntradayView Output, RecipeChartGroup[] Groups,
    ChartAxis? PriceAxis, ChartAxis? RoiAxis)
{
    private static readonly string[] IngredientColors =
        ["#a5f3fc", "#c4b5fd", "#86efac", "#93c5fd", "#5eead4", "#e0e7ff"];
    private static readonly string[] OutputColors = ["#fbbf24", "#fb923c", "#fb7185", "#f87171"];
    public const string VendorSellColor = "#64748b";
    public const string RoiColor = "#fcd34d";

    internal static RecipeChart[] Create(RecipePageData details, RecipeProfitView view)
    {
        var inputs = RecipePricing.Ingredients(details.Recipe!).Select(item => item.ItemId).Distinct().ToArray();
        var alternatives = RecipePricing.Outputs(details.Recipe!);
        var outputIds = alternatives.SelectMany(alternative => alternative).Select(item => item.ItemId).Distinct().ToArray();
        var outputColors = outputIds.Select((id, index) => (Id: id, Color: OutputColorAt(index)))
            .ToDictionary(item => item.Id, item => item.Color);
        return alternatives.SelectMany(alternative => alternative
            .Select(item => item.ItemId).Distinct().Select(id => Build(alternative.Key, id))).ToArray();

        string OutputColorAt(int index)
        {
            if (index < OutputColors.Length)
                return OutputColors[index];
            var hue = 330m + 25m * (index - OutputColors.Length + 1) / (outputIds.Length - OutputColors.Length + 1);
            return FormattableString.Invariant($"hsl({hue:0.##} 72% 66%)");
        }

        RecipeChart Build(BattleNetRecipeItemKind kind, int outputId)
        {
            var output = view.Auction.GetValueOrDefault(outputId) ?? new(null,
                [new(DayGroup.All, Enumerable.Range(0, 24).Select(_ => new IntradayHour(null, null, [], 0, 0, 0)).ToArray())], 0);
            var plots = view.Groups.Select((group, index) =>
            {
                var sale = group.Alternatives.Single(sale => sale.Kind == kind);
                var series = inputs.Select((id, color) =>
                {
                    var values = view.Auction.GetValueOrDefault(id)?.Plots[index].Hours.Select(hour => hour.P5).ToArray()
                        ?? new decimal?[24];
                    var vendor = group.VendorPurchases.TryGetValue(id, out var price) ? price : (decimal?)null;
                    var stroke = color < IngredientColors.Length ? IngredientColors[color]
                        : FormattableString.Invariant($"hsl({190m + 90m * (color - IngredientColors.Length + 1) / (inputs.Length - IngredientColors.Length + 1):0.##} 72% 68%)");
                    return new RecipeChartSeries(details.Items[id].Name, stroke,
                        values, vendor);
                }).ToArray();
                var sellPrice = sale.VendorSales.TryGetValue(outputId, out var vendorPrice) ? vendorPrice : (decimal?)null;
                return new RecipeChartGroup(series, sellPrice, sale.Roi);
            }).ToArray();

            var prices = plots.SelectMany(group => group.Prices).SelectMany(series => series.Values.Append(series.Vendor))
                .OfType<decimal>().ToArray();
            ChartAxis? priceAxis = output.Bands is { } bands ? new(bands.AxisLower, bands.AxisUpper) : null;
            if (prices.Length > 0)
                priceAxis = ChartAxis.Cover(Math.Floor(Math.Min(priceAxis?.Lower ?? prices.Min(), prices.Min())),
                    Math.Ceiling(Math.Max(priceAxis?.Upper ?? prices.Max(), prices.Max())));
            var roi = plots.SelectMany(group => group.Roi).OfType<decimal>().ToArray();
            // Include break-even in the displayed range for comparison across day groups.
            var roiAxis = roi.Length == 0 ? null : ChartAxis.Cover(Math.Min(0, roi.Min()), Math.Max(0, roi.Max()));
            var name = details.Items[outputId].Name;
            return new(kind == BattleNetRecipeItemKind.Output ? name : $"{name} · {RecipePricing.ItemRole(kind)}",
                name, outputColors[outputId], output, plots, priceAxis, roiAxis);
        }
    }

    internal static string Percent(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture) + "%";
}
