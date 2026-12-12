using Core.Data;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WoWAHStats.Services;

namespace WoWAHStats.Components.Pages;

internal sealed class IntradayChartData(IDbContextFactory<AppDbContext> contexts, IOptions<IntradayChartOptions> options)
{
    public async Task<IntradayView> LoadAsync(HouseOption house, int itemId, LocalWindow window, TimeZoneInfo zone,
        DayMode mode, CancellationToken token)
    {
        DayGroup[] groups = mode switch
        {
            DayMode.Compare => [DayGroup.Weekday, DayGroup.Weekend],
            DayMode.Weekdays => [DayGroup.Weekday],
            DayMode.Weekends => [DayGroup.Weekend],
            _ => [DayGroup.All]
        };
        var hours = groups.ToDictionary(group => group,
            _ => Enumerable.Range(0, 24).Select(_ => new HourDistribution()).ToArray());
        var slots = window.Slots(zone, mode).ToArray();
        if (slots.Length > 0)
            await ReadAsync(house, itemId, slots, hours, token);

        var pooled = hours.Values.SelectMany(day => day).SelectMany(hour => hour.UnitsByPrice)
            .GroupBy(level => level.Key)
            .Select(price => new ListedPrice(price.Key, price.Sum(level => level.Value)))
            .OrderBy(level => level.Price).ToArray();
        var bands = pooled.Length == 0 ? null : IntradayBands.Create(pooled, options.Value.MaxPriceBands);
        var plots = hours.Select(day => new IntradayPlot(day.Key,
            day.Value.Select(hour => hour.Calculate(bands)).ToArray())).ToArray();
        var maximum = plots.SelectMany(plot => plot.Hours).SelectMany(hour => hour.BandAverages)
            .DefaultIfEmpty().Max();
        return new(bands, plots, maximum);
    }

    private async Task ReadAsync(HouseOption house, int itemId, LocalSlot[] slots,
        Dictionary<DayGroup, HourDistribution[]> hours, CancellationToken token)
    {
        await using var db = await contexts.CreateDbContextAsync(token);
        var start = slots[0].Bounds.StartUtc;
        var end = slots[^1].Bounds.EndUtc;
        // A left join keeps scans with no eligible listings and reads the whole window from one SQLite snapshot.
        var rows =
            from scan in db.CommoditySnapshots.AsNoTracking()
            let time = scan.UpstreamSnapshotUtc ?? scan.DownloadedUtc
            where scan.Region == house.Region && scan.HouseId == house.HouseId && time >= start && time < end
            from listing in scan.Observations.Where(o =>
                o.ItemId == itemId && o.UnitPriceCopper > 0 && o.Quantity > 0).DefaultIfEmpty()
            orderby time, scan.Id
            select new { scan.Id, Time = time, Price = (long?)listing!.UnitPriceCopper, Units = (long?)listing!.Quantity };

        var index = 0;
        long? countedScan = null;
        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(token))
        {
            while (row.Time >= slots[index].Bounds.EndUtc)
                index++;
            var slot = slots[index];
            if (row.Time < slot.Bounds.StartUtc)
                continue;

            var hour = hours[slot.Group.Days][slot.Group.Hour];
            if (row.Id != countedScan)
            {
                hour.ScanCount++;
                countedScan = row.Id;
            }
            if (row.Price is { } price && row.Units is { } units)
                hour.UnitsByPrice[price] = hour.UnitsByPrice.GetValueOrDefault(price) + units;
        }
    }

    private sealed class HourDistribution
    {
        public int ScanCount { get; set; }
        public SortedDictionary<decimal, decimal> UnitsByPrice { get; } = [];

        public IntradayHour Calculate(IntradayBands? bands)
        {
            var averages = new decimal[bands?.Brackets.Count ?? 0];
            if (bands is null || UnitsByPrice.Count == 0)
                return new(null, null, averages, 0, 0, 0);

            var prices = UnitsByPrice.Select(level => new ListedPrice(level.Key, level.Value)).ToArray();
            var total = prices.Sum(level => level.Units);
            decimal below = 0, above = 0;
            foreach (var level in prices)
            {
                averages[bands.Brackets.IndexOf(level.Price)] += level.Units;
                if (level.Price < bands.Brackets.Lower)
                    below += level.Units;
                if (level.Price > bands.Brackets.Upper)
                    above += level.Units;
            }
            for (var index = 0; index < averages.Length; index++)
                averages[index] /= ScanCount;

            return new(ListedPrice.Percentile(prices, total * 0.05m), ListedPrice.Percentile(prices, total * 0.50m),
                averages, total / ScanCount, below / ScanCount, above / ScanCount);
        }
    }
}

public sealed record IntradayView(IntradayBands? Bands, IReadOnlyList<IntradayPlot> Plots, decimal MaximumAverage)
{
    public double Intensity(decimal average) => average == 0 ? 0
        : Math.Log(1 + (double)average) / Math.Log(1 + (double)MaximumAverage);
}

public sealed record IntradayPlot(DayGroup Days, IReadOnlyList<IntradayHour> Hours)
{
    public bool HasListings => Hours.Any(hour => hour.P5 is not null);
    public string Label => Days switch { DayGroup.Weekday => "Weekdays", DayGroup.Weekend => "Weekends", _ => "All days" };
    internal IntradayCurve P5 { get; } = IntradayCurve.Create(Hours.Select(hour => hour.P5).ToArray());
    internal IntradayCurve Median { get; } = IntradayCurve.Create(Hours.Select(hour => hour.Median).ToArray());
}

public sealed record IntradayHour(decimal? P5, decimal? Median, IReadOnlyList<decimal> BandAverages,
    decimal TotalAverage, decimal BelowAverage, decimal AboveAverage);

public sealed record IntradayBands(PriceBrackets Brackets, decimal AxisLower, decimal AxisUpper)
{
    public static IntradayBands Create(IReadOnlyList<ListedPrice> pooled, int maximum)
    {
        var (lower, upper) = pooled.Count > maximum
            ? PriceBrackets.SelectBounds(pooled, pooled.Sum(level => level.Units))
            : (pooled[0].Price, pooled[^1].Price);
        var span = upper - lower;
        var padding = (span == 0 ? lower : span) * 0.05m;
        var count = span == 0 ? 1 : (int)Math.Min(maximum, decimal.Floor(span));
        return new(new(lower, upper, count), Math.Max(0, lower - padding), upper + padding);
    }

    // Chart coordinates grow downward. A single price occupies the middle third.
    public decimal Y(decimal price) => (AxisUpper - price) / (AxisUpper - AxisLower) * 100;
    public decimal BandY(int edge) => Brackets.Lower == Brackets.Upper
        ? (2 - edge) * 100m / 3
        : Y(Brackets.Boundary(edge));

    public static long DisplayCopper(decimal price) => (long)Math.Min(long.MaxValue, decimal.Ceiling(price));
}
