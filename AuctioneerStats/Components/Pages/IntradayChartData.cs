using AuctioneerStats.Components.Shared;
using AuctioneerStats.Services.Models;

namespace AuctioneerStats.Components.Pages;

public sealed record IntradayChartHour(bool Observed, decimal? P5, decimal? P50, decimal AverageTotalUnits)
{
    public decimal[] AverageUnits { get; init; } = [];
    public decimal AverageUnitsAboveRange { get; init; }
}

public sealed record IntradayChartGroup(HistoryDayGroup DayGroup, IntradayChartHour[] Hours)
{
    internal IntradayPriceCurve P5Curve { get; } = IntradayPriceCurve.Create(Hours.Select(hour => hour.P5).ToArray());
    internal IntradayPriceCurve P50Curve { get; } = IntradayPriceCurve.Create(Hours.Select(hour => hour.P50).ToArray());
}

public sealed record IntradayChartData(decimal[] BandEdges, decimal MinPrice, decimal MaxPrice,
    decimal MaxAverageUnits, IntradayChartGroup[] Groups)
{
    public static IntradayChartData Create(IReadOnlyList<LocalAuctionHour> hours,
        IReadOnlyList<IntradayHourDistribution> distributions)
    {
        var grouped = hours.Select((hour, index) => (hour, Distribution: distributions[index]))
            .GroupBy(pair => pair.hour.DayGroup)
            .Select(group =>
            {
                var ordered = group.OrderBy(pair => pair.hour.Hour).Select(pair => pair.Distribution).ToArray();
                return (Chart: new IntradayChartGroup(group.Key, ordered.Select(Summarize).ToArray()), Hours: ordered);
            }).ToArray();
        var groups = grouped.Select(group => group.Chart).ToArray();
        var pricedHours = distributions.Where(hour => hour.UnitsByPrice.Count > 0).ToArray();
        if (pricedHours.Length == 0)
        {
            return new IntradayChartData([], 0, 0, 0, groups);
        }

        var lowest = pricedHours.Min(hour => hour.UnitsByPrice.First().Key);
        var highest = Math.Max(lowest,
            groups.SelectMany(group => group.P5Curve.PlottedPrices.Concat(group.P50Curve.PlottedPrices)).Max());
        var flat = highest == lowest;
        var padding = (flat ? highest : highest - lowest) * 0.05m;
        var minPrice = flat ? lowest - padding : lowest;
        var maxPrice = highest + padding;
        var maxBandPrice = Math.Min(maxPrice, pricedHours.Max(hour => hour.UnitsByPrice.Last().Key));
        decimal[] edges = lowest == maxBandPrice ? [lowest, lowest] : Enumerable.Range(0, 26)
            .Select(index => index == 25 ? maxBandPrice : lowest + (maxBandPrice - lowest) * index / 25).ToArray();

        foreach (var (chart, inputs) in grouped)
        {
            for (var index = 0; index < inputs.Length; index++)
            {
                chart.Hours[index] = AddBands(chart.Hours[index], inputs[index], edges);
            }
        }

        var maxAverage = groups.SelectMany(group => group.Hours)
            .SelectMany(hour => hour.AverageUnits).DefaultIfEmpty().Max();
        return new IntradayChartData(edges, minPrice, maxPrice, maxAverage, groups);
    }

    private static IntradayChartHour Summarize(IntradayHourDistribution hour)
    {
        var totalUnits = hour.UnitsByPrice.Values.Sum();
        if (totalUnits == 0)
        {
            return new IntradayChartHour(hour.SnapshotCount > 0, null, null, 0);
        }

        decimal? p5 = null;
        decimal? p50 = null;
        long cumulativeUnits = 0;
        foreach (var (price, quantity) in hour.UnitsByPrice)
        {
            cumulativeUnits += quantity;
            if (cumulativeUnits >= totalUnits * 0.05m)
            {
                p5 ??= price;
            }
            if (cumulativeUnits >= totalUnits * 0.50m)
            {
                p50 = price;
                break;
            }
        }
        return new IntradayChartHour(true, p5, p50, (decimal)totalUnits / hour.SnapshotCount);
    }

    private static IntradayChartHour AddBands(IntradayChartHour summary, IntradayHourDistribution hour, decimal[] edges)
    {
        var averageUnits = new decimal[edges.Length - 1];
        long aboveRange = 0;
        var band = 0;
        foreach (var (price, quantity) in hour.UnitsByPrice)
        {
            if (price > edges[^1])
            {
                aboveRange += quantity;
                continue;
            }
            while (band < averageUnits.Length - 1 && price >= edges[band + 1])
            {
                band++;
            }
            averageUnits[band] += quantity;
        }

        if (hour.SnapshotCount > 0)
        {
            for (var index = 0; index < averageUnits.Length; index++)
            {
                averageUnits[index] /= hour.SnapshotCount;
            }
        }
        return summary with
        {
            AverageUnits = averageUnits,
            AverageUnitsAboveRange = hour.SnapshotCount == 0 ? 0 : (decimal)aboveRange / hour.SnapshotCount
        };
    }
}
