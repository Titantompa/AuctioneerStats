using System.Security.Cryptography;
using System.Text.Json;
using Core.Data;
using Core.Data.Entities;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;
using WoWAHStats.Components.Pages;

namespace WoWAHStats.Services;

public sealed record RecipeHour(long? Cost, long? Revenue, long? Profit);
public sealed record RecipeBuy(int ItemId, int? Hour, long? Price, long? VendorPrice);
public sealed record RecipeSell(BattleNetRecipeItemKind Kind, int? Hour, long? Revenue, long? CrossHourProfit,
    bool UsesMidpoint, RecipeHour[] Hours, decimal?[] Roi, Dictionary<int, decimal> VendorSales);
public sealed record RecipeProfitGroup(RecipeBuy[] Buys, RecipeSell[] Alternatives, Dictionary<int, decimal> VendorPurchases);
public sealed record RecipeScanCapacity(DateTime ScanUtc, decimal Crafts);
internal sealed record RecipeProfitView(RecipeProfitGroup[] Groups, Dictionary<int, IntradayView> Auction);

public sealed class RecipeProfit(IDbContextFactory<AppDbContext> contexts, TimeProvider clock,
    IntradayChartData? chartData = null)
{
    private readonly SemaphoreSlim _calculations = new(1);

    // Each group contains 24 buckets in clock-hour order. Each bucket may contain multiple UTC intervals.
    public async Task<RecipeProfitGroup[]?> GetAsync(HouseOption house, int recipeId,
        IReadOnlyList<UtcSlot[][]> groups, CancellationToken token) =>
        (await LoadAsync(house, recipeId, groups, null, token))?.Groups;

    internal Task<RecipeProfitView?> GetViewAsync(HouseOption house, int recipeId, LocalWindow window,
        TimeZoneInfo zone, DayMode mode, CancellationToken token) =>
        LoadAsync(house, recipeId, IntradayChartData.Buckets(window, zone, mode), LocalWindow.DayGroups(mode), token);

    private async Task<RecipeProfitView?> LoadAsync(HouseOption house, int recipeId,
        IReadOnlyList<UtcSlot[][]> groups, DayGroup[]? days, CancellationToken token)
    {
        // A superseded circuit request must be able to unwind before its replacement opens a SQLite transaction.
        await _calculations.WaitAsync(token);
        try
        {
            return await GetOrCalculateAsync(house, recipeId, groups, days, token);
        }
        finally
        {
            _calculations.Release();
        }
    }

    private async Task<RecipeProfitView?> GetOrCalculateAsync(HouseOption house, int recipeId,
        IReadOnlyList<UtcSlot[][]> groups, DayGroup[]? days, CancellationToken token)
    {
        await using var db = await contexts.CreateDbContextAsync(token);
        // SQLite begins an immediate write transaction. Reads and inserts share the import and cleanup write lock.
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var ns = ItemCatalog.NamespacePrefix + house.Region;
        var recipe = await RecipeCatalog.CompleteRecipes(db).Where(row => row.Namespace == ns && row.RecipeId == recipeId)
            .Include(row => row.Items.OrderBy(item => item.Position)).SingleOrDefaultAsync(token);
        if (recipe is null || !RecipePricing.Complete(recipe) || !await Scans(db, house).AnyAsync(token))
            return null;

        var inputs = RecipePricing.Ingredients(recipe).Select(item => item.ItemId).Distinct().Order().ToArray();
        var outputs = RecipePricing.Outputs(recipe).SelectMany(group => group.Select(item => item.ItemId))
            .Distinct().Order().ToArray();
        var ids = inputs.Union(outputs).ToArray();
        var vendor = (await db.BattleNetItems.AsNoTracking().Where(item => item.Namespace == ns
                && item.Locale == recipe.Locale && ids.Contains(item.ItemId)).ToListAsync(token))
            .ToDictionary(item => item.ItemId, VendorPrices.From);

        var canonical = groups.Select((group, index) =>
        {
            var hours = group.Select(hour => hour.OrderBy(slot => slot.StartUtc).ThenBy(slot => slot.EndUtc).ToArray()).ToArray();
            var key = JsonSerializer.Serialize(hours.Select(hour =>
                hour.Select(slot => new[] { slot.StartUtc.Ticks, slot.EndUtc.Ticks })));
            return (Hours: hours, Key: key, Index: index);
        }).OrderBy(group => group.Key, StringComparer.Ordinal).ToArray();
        var identity = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 2,
            Groups = canonical.Select(group => group.Key),
            Purchases = inputs.Select(id => vendor[id].Purchase),
            Sales = outputs.Select(id => vendor[id].Sell)
        });
        var key = Convert.ToHexString(SHA256.HashData(identity));
        var saved = await db.RecipeProfitCache.AsNoTracking().Where(view => view.Namespace == ns
                && view.Locale == recipe.Locale && view.RecipeId == recipeId && view.Region == house.Region
                && view.HouseId == house.HouseId && view.ViewKey == key)
            .Select(view => view.ResultJson).SingleOrDefaultAsync(token);

        Dictionary<int, IntradayChartData.HourPrices?[][]>? distributions = null;
        if (saved is null || days is not null)
        {
            // Chart data uses all saved scans, including those with no listings for a recipe item.
            distributions = chartData is null
                ? await IntradayChartData.ReadAsync(db, house, ids, groups, token, cache: null)
                : await chartData.ReadAsync(db, house, ids, groups, token);
        }
        RecipeProfitGroup[] result;
        if (saved is not null)
        {
            result = JsonSerializer.Deserialize<RecipeProfitGroup[]>(saved)!;
        }
        else
        {
            var intervals = canonical.SelectMany(group => group.Hours.SelectMany(hour => hour))
                .OrderBy(interval => interval.StartUtc).ToArray();
            result = canonical.Select(group =>
            {
                var prices = Enumerable.Range(0, 24).Select(hour => distributions!
                    .Where(item => item.Value[group.Index][hour] is not null)
                    .ToDictionary(item => item.Key, item => item.Value[group.Index][hour]!.P5)).ToArray();
                return Calculate(recipe, vendor, prices, group.Hours.Select(hour => hour.Length > 0).ToArray());
            }).ToArray();
            var entry = new RecipeProfitCache
            {
                Namespace = ns, Locale = recipe.Locale, RecipeId = recipeId, Region = house.Region, HouseId = house.HouseId,
                ViewKey = key, CalculatedUtc = clock.GetUtcNow().UtcDateTime, ResultJson = JsonSerializer.Serialize(result)
            };
            foreach (var id in ids)
                entry.Items.Add(new() { ItemId = id });
            foreach (var bounds in MergeIntervals(intervals))
                entry.Intervals.Add(new() { StartUtc = bounds.StartUtc, EndUtc = bounds.EndUtc });
            db.RecipeProfitCache.Add(entry);
            await db.SaveChangesAsync(token);
        }

        await transaction.CommitAsync(token);
        var ordered = new RecipeProfitGroup[canonical.Length];
        for (var index = 0; index < ordered.Length; index++)
            ordered[canonical[index].Index] = result[index];
        var auction = days is null ? [] : distributions!.ToDictionary(item => item.Key, item =>
            chartData?.BuildView(item.Value, days)
                ?? IntradayChartData.BuildView(item.Value, days, IntradayChartOptions.DefaultMaxPriceBands));
        return new(ordered, auction);
    }

    public async Task<RecipeScanCapacity?> GetCapacityAsync(HouseOption house, BattleNetRecipe recipe, CancellationToken token)
    {
        await using var db = await contexts.CreateDbContextAsync(token);
        var required = RecipePricing.Ingredients(recipe).GroupBy(item => item.ItemId)
            .ToDictionary(group => group.Key, group => group.Sum(RecipePricing.Quantity));
        var ids = required.Keys.ToArray();
        var latest = Scans(db, house).OrderByDescending(scan => scan.UpstreamSnapshotUtc ?? scan.DownloadedUtc)
            .ThenByDescending(scan => scan.Id).Take(1);
        var rows = await (from scan in latest
            from listing in scan.Observations.Where(level =>
                level.UnitPriceCopper > 0 && level.Quantity > 0 && ids.Contains(level.ItemId)).DefaultIfEmpty()
            select new { Utc = scan.UpstreamSnapshotUtc ?? scan.DownloadedUtc, Item = (int?)listing!.ItemId,
                Units = (long?)listing!.Quantity }).ToListAsync(token);
        if (rows.Count == 0)
            return null;
        var supply = rows.Where(row => row.Item.HasValue).GroupBy(row => row.Item!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(row => (decimal)row.Units!.Value));
        return new(rows[0].Utc, decimal.Floor(required.Min(item => supply.GetValueOrDefault(item.Key) / item.Value)));
    }

    internal static RecipeProfitGroup VendorOnly(BattleNetRecipe recipe, IReadOnlyDictionary<int, CraftingItem> items) =>
        Calculate(recipe, items.ToDictionary(pair => pair.Key, pair => pair.Value.Vendor), EmptyHours(),
            Enumerable.Repeat(true, 24).ToArray());

    private static RecipeProfitGroup Calculate(BattleNetRecipe recipe, IReadOnlyDictionary<int, VendorPrices> vendors,
        Dictionary<int, decimal>[] auction, bool[] includedHours)
    {
        var inputs = RecipePricing.Ingredients(recipe).ToArray();
        var best = inputs.Select(item => item.ItemId).Distinct().ToDictionary(id => id, id =>
        {
            var cheapest = Enumerable.Range(0, auction.Length).Where(hour => auction[hour].ContainsKey(id))
                .OrderBy(hour => auction[hour][id]).Select(hour => (int?)hour).FirstOrDefault();
            var vendor = vendors[id].Purchase;
            return (Hour: cheapest, Price: cheapest.HasValue ? auction[cheapest.Value][id] : vendor, Vendor: vendor);
        });

        decimal? Price(int hour, int id) => auction[hour].TryGetValue(id, out var value) ? value : null;
        var bestCost = RecipePricing.Total(inputs, id => best[id].Price);
        var costs = Enumerable.Range(0, 24).Select(hour => includedHours[hour] ? RecipePricing.Total(inputs,
            id => best[id].Hour.HasValue ? Price(hour, id) : best[id].Vendor) : null).ToArray();
        var alternatives = RecipePricing.Outputs(recipe).Select(outputs =>
        {
            var selectedVendor = outputs.Select(item => item.ItemId).Distinct()
                .Where(id => vendors[id].Sell.HasValue && Enumerable.Range(0, 24).Any(hour =>
                    includedHours[hour] && !RecipePricing.UseAuction(Price(hour, id) * RecipePricing.AuctionProceeds,
                        vendors[id].Sell)))
                .ToDictionary(id => id, id => vendors[id].Sell!.Value);
            var revenues = Enumerable.Range(0, 24).Select(hour => includedHours[hour] ? RecipePricing.Total(outputs,
                id => RecipePricing.NetOutput(Price(hour, id), vendors[id].Sell)) : null).ToArray();
            var hour = Enumerable.Range(0, 24).Where(hour => revenues[hour].HasValue)
                .OrderByDescending(hour => revenues[hour]).Select(hour => (int?)hour).FirstOrDefault();
            var bestRevenue = hour.HasValue ? revenues[hour.Value] : null;
            var vendorRevenue = RecipePricing.Total(outputs, id => vendors[id].Sell);
            if (vendorRevenue.HasValue && (!bestRevenue.HasValue || vendorRevenue >= bestRevenue))
            {
                hour = null;
                bestRevenue = vendorRevenue;
            }
            return new RecipeSell(outputs.Key, hour, RecipePricing.WholeCopper(bestRevenue),
                RecipePricing.WholeCopper(bestRevenue - bestCost), inputs.Concat(outputs).Any(item => item.Quantity is null),
                costs.Zip(revenues, (cost, revenue) => new RecipeHour(RecipePricing.WholeCopper(cost),
                    RecipePricing.WholeCopper(revenue), RecipePricing.WholeCopper(revenue - cost))).ToArray(),
                costs.Zip(revenues, (cost, revenue) => cost is > 0 && revenue.HasValue
                    ? (revenue.Value - cost.Value) / cost.Value * 100 : (decimal?)null).ToArray(), selectedVendor);
        }).ToArray();
        return new(best.Select(entry => new RecipeBuy(entry.Key, entry.Value.Hour, RecipePricing.WholeCopper(entry.Value.Price),
            RecipePricing.WholeCopper(entry.Value.Vendor))).ToArray(), alternatives, best
            .Where(item => item.Value is { Hour: null, Vendor: not null })
            .ToDictionary(item => item.Key, item => item.Value.Vendor!.Value));
    }

    private static IEnumerable<UtcSlot> MergeIntervals(UtcSlot[] intervals)
    {
        if (intervals.Length == 0)
            yield break;
        var current = intervals[0];
        foreach (var next in intervals.Skip(1))
        {
            if (current.EndUtc == next.StartUtc)
                current = new(current.StartUtc, next.EndUtc);
            else
            {
                yield return current;
                current = next;
            }
        }
        yield return current;
    }

    private static Dictionary<int, decimal>[] EmptyHours() =>
        Enumerable.Range(0, 24).Select(_ => new Dictionary<int, decimal>()).ToArray();

    private static IQueryable<CommoditySnapshot> Scans(AppDbContext db, HouseOption house) =>
        db.CommoditySnapshots.AsNoTracking().Where(scan => scan.Region == house.Region && scan.HouseId == house.HouseId);
}
