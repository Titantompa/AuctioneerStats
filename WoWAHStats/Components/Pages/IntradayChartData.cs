using Core.Data;
using Core.Statistics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using WoWAHStats.Services;

namespace WoWAHStats.Components.Pages;

public sealed class IntradayChartData(IDbContextFactory<AppDbContext> contexts, IOptions<IntradayChartOptions> options)
    : IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 200_000 });

    internal async Task<IntradayView> LoadAsync(HouseOption house, int itemId, LocalWindow window, TimeZoneInfo zone,
        DayMode mode, CancellationToken token)
    {
        var days = LocalWindow.DayGroups(mode);
        await using var db = await contexts.CreateDbContextAsync(token);
        await db.Database.OpenConnectionAsync(token);
        await using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        await db.Database.UseTransactionAsync(transaction, token);
        var items = await ReadAsync(db, house, [itemId], Buckets(window, zone, mode), token, _cache);
        return BuildView(items[itemId], days, options.Value.MaxPriceBands);
    }

    internal static UtcSlot[][][] Buckets(LocalWindow window, TimeZoneInfo zone, DayMode mode)
    {
        var slots = window.Slots(zone, mode).ToLookup(slot => slot.Group, slot => slot.Bounds);
        return LocalWindow.DayGroups(mode).Select(day => Enumerable.Range(0, 24)
            .Select(hour => slots[new HourGroup(hour, day)].ToArray()).ToArray()).ToArray();
    }

    internal Task<Dictionary<int, HourPrices?[][]>> ReadAsync(AppDbContext db, HouseOption house, int[] ids,
        IReadOnlyList<UtcSlot[][]> groups, CancellationToken token) => ReadAsync(db, house, ids, groups, token, _cache);

    internal IntradayView BuildView(HourPrices?[][] measured, DayGroup[] days) =>
        BuildView(measured, days, options.Value.MaxPriceBands);

    internal static IntradayView BuildView(HourPrices?[][] measured, DayGroup[] days, int maxBands)
    {
        var populated = measured.SelectMany(day => day).OfType<HourPrices>().ToArray();
        var bands = SelectBands(populated, maxBands);
        var emptyHour = new IntradayHour(null, null, new decimal[bands?.Brackets.Count ?? 0], 0, 0, 0);
        var plots = measured.Select((hours, group) => new IntradayPlot(days[group],
            hours.Select(hour => hour?.Bin(bands!) ?? emptyHour).ToArray())).ToArray();
        var maximum = plots.SelectMany(plot => plot.Hours).SelectMany(hour => hour.BandAverages)
            .DefaultIfEmpty().Max();
        return new(bands, plots, maximum);
    }

    private static IntradayBands? SelectBands(HourPrices[] hours, int maximum)
    {
        if (hours.Length == 0)
            return null;

        var lower = hours.Min(hour => hour.P5);
        var upper = hours.Max(hour => hour.P95);
        if (lower == upper)
        {
            lower = hours.Min(hour => hour.Levels[0].Price);
            upper = hours.Max(hour => hour.Levels[^1].Price);
        }
        return IntradayBands.Create(lower, upper, maximum);
    }

    internal static async Task<Dictionary<int, HourPrices?[][]>> ReadAsync(AppDbContext db, HouseOption house,
        int[] ids, IReadOnlyList<UtcSlot[][]> groups, CancellationToken token, MemoryCache? cache = null)
    {
        var intervals = groups.SelectMany((hours, group) => hours.SelectMany((slots, hour) =>
            slots.Select(slot => (Bounds: slot, Group: group, Hour: hour))))
            .OrderBy(interval => interval.Bounds.StartUtc).ToArray();
        var result = ids.ToDictionary(id => id, _ => new HourPrices?[groups.Count][]);
        var scansByGroup = Enumerable.Range(0, groups.Count).Select(_ => new List<(long Id, int Hour)>()).ToArray();
        var scans = db.CommoditySnapshots.AsNoTracking()
            .Where(scan => scan.Region == house.Region && scan.HouseId == house.HouseId);
        if (intervals.Length > 0)
        {
            var start = intervals[0].Bounds.StartUtc;
            var end = intervals.Max(interval => interval.Bounds.EndUtc);
            var rows = scans.Select(scan => new { scan.Id, Time = scan.UpstreamSnapshotUtc ?? scan.DownloadedUtc })
                .Where(scan => scan.Time >= start && scan.Time < end).OrderBy(scan => scan.Time).ThenBy(scan => scan.Id);
            var index = 0;
            await foreach (var scan in rows.AsAsyncEnumerable().WithCancellation(token))
            {
                while (index < intervals.Length && scan.Time >= intervals[index].Bounds.EndUtc)
                    index++;
                if (index == intervals.Length)
                    break;
                var interval = intervals[index];
                if (scan.Time >= interval.Bounds.StartUtc)
                    scansByGroup[interval.Group].Add((scan.Id, interval.Hour));
            }
        }

        // Commodity snapshots are immutable. Their IDs and bucket assignments also capture scans
        // without listings, which can change supply averages without changing any price percentile.
        var missing = new Dictionary<(int Group, int Item), (string Fingerprint, HourDistribution[] Hours)>();
        var scanBuckets = new Dictionary<long, (int Group, int Hour)>();
        for (var group = 0; group < groups.Count; group++)
        {
            var groupScans = scansByGroup[group];
            var fingerprint = Convert.ToHexString(SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                groupScans.Select(scan => new[] { scan.Id, scan.Hour }))));
            var counts = groupScans.ToLookup(scan => scan.Hour);
            foreach (var id in ids)
            {
                if (groupScans.Count == 0)
                    result[id][group] = new HourPrices?[24];
                else if (cache is not null && cache.TryGetValue((house.Region, house.HouseId, fingerprint, id),
                             out HourPrices?[]? hit))
                    result[id][group] = hit!;
                else
                    missing.Add((group, id), (fingerprint, Enumerable.Range(0, 24)
                        .Select(hour => new HourDistribution(counts[hour].Count())).ToArray()));
            }
            if (missing.Keys.Any(key => key.Group == group))
                foreach (var scan in groupScans)
                    scanBuckets.Add(scan.Id, (group, scan.Hour));
        }

        if (missing.Count == 0)
            return result;

        var scanIds = scanBuckets.Keys.ToArray();
        var itemIds = missing.Keys.Select(key => key.Item).Distinct().ToArray();
        var listings = from scan in scans
            where scanIds.Contains(scan.Id)
            from listing in scan.Observations
            where itemIds.Contains(listing.ItemId) && listing.UnitPriceCopper > 0 && listing.Quantity > 0
            select new { scan.Id, listing.ItemId, listing.UnitPriceCopper, listing.Quantity };
        await foreach (var listing in listings.AsAsyncEnumerable().WithCancellation(token))
        {
            var (group, hour) = scanBuckets[listing.Id];
            if (missing.TryGetValue((group, listing.ItemId), out var entry))
            {
                var levels = entry.Hours[hour].UnitsByPrice;
                levels[listing.UnitPriceCopper] = levels.GetValueOrDefault(listing.UnitPriceCopper) + listing.Quantity;
            }
        }

        foreach (var ((group, id), (fingerprint, hours)) in missing)
        {
            var measured = hours.Select(hour => hour.Measure()).ToArray();
            result[id][group] = measured;
            cache?.Set((house.Region, house.HouseId, fingerprint, id), measured, new MemoryCacheEntryOptions()
                .SetSize(24 + measured.Sum(hour => hour?.Levels.Length ?? 0)).SetAbsoluteExpiration(TimeSpan.FromMinutes(10)));
        }
        return result;
    }

    public void Dispose() => _cache.Dispose();

    private sealed class HourDistribution(int scanCount)
    {
        public SortedDictionary<decimal, decimal> UnitsByPrice { get; } = [];

        public HourPrices? Measure()
        {
            if (UnitsByPrice.Count == 0)
                return null;

            var prices = UnitsByPrice.Select(level => new ListedPrice(level.Key, level.Value)).ToArray();
            var total = prices.Sum(level => level.Units);
            return new(prices, scanCount, total, ListedPrice.Percentile(prices, total * 0.05m),
                ListedPrice.Percentile(prices, total * 0.50m), ListedPrice.Percentile(prices, total * 0.95m));
        }
    }

    internal sealed record HourPrices(ListedPrice[] Levels, int ScanCount, decimal Total, decimal P5, decimal Median,
        decimal P95)
    {
        public IntradayHour Bin(IntradayBands bands)
        {
            var averages = new decimal[bands.Brackets.Count];
            decimal below = 0, above = 0;
            foreach (var level in Levels)
            {
                averages[bands.Brackets.IndexOf(level.Price)] += level.Units;
                if (level.Price < bands.Brackets.Lower)
                    below += level.Units;
                if (level.Price > bands.Brackets.Upper)
                    above += level.Units;
            }
            for (var index = 0; index < averages.Length; index++)
                averages[index] /= ScanCount;

            return new(P5, Median, averages, Total / ScanCount, below / ScanCount, above / ScanCount);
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
    internal static IntradayBands Create(decimal lower, decimal upper, int maximum)
    {
        var span = upper - lower;
        if (span == 0)
            return new(new(lower, upper, 1), Math.Max(0, lower - 1), upper + 1);

        var count = (int)Math.Min(maximum, decimal.Floor(span));
        return new(new(lower, upper, count), lower, upper);
    }

    // Chart coordinates grow downward. A single price occupies the middle third.
    public decimal Y(decimal price) => (AxisUpper - price) / (AxisUpper - AxisLower) * 100;
    public decimal BandY(int edge) => Brackets.Lower == Brackets.Upper
        ? (2 - edge) * 100m / 3
        : Y(Brackets.Boundary(edge));

    public static long DisplayCopper(decimal price) => (long)Math.Min(long.MaxValue, decimal.Ceiling(price));
}
