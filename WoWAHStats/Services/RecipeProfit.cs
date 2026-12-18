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
public sealed record RecipeBestHour(int Hour, long Profit, decimal? Roi, bool VendorOnly);
public sealed record RecipeSell(BattleNetRecipeItemKind Kind, int? Hour, long? Revenue, long? CrossHourProfit,
    bool UsesMidpoint, RecipeHour[] Hours, decimal?[] Roi, Dictionary<int, decimal> VendorSales)
{
    public RecipeBestHour? BestSameHour { get; init; }
}
public sealed record RecipeProfitGroup(RecipeBuy[] Buys, RecipeSell[] Alternatives, Dictionary<int, decimal> VendorPurchases);
public sealed record RecipeScanCapacity(DateTime ScanUtc, decimal Crafts);
internal sealed record RecipeProfitView(RecipeProfitGroup[] Groups, Dictionary<int, IntradayView> Auction);
internal sealed record RecipeScreenerRow(int RecipeId, string Name, BattleNetRecipeItemKind Kind, DayGroup Day,
    bool UsesMidpoint, RecipeBestHour Best);
internal sealed record RecipeScreenerResult(LocalWindow? Window, bool HasMatches, RecipeScreenerRow[] Rows);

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

    internal async Task<RecipeScreenerResult> SearchAsync(HouseOption house, string name, Lookback lookback,
        TimeZoneInfo zone, DayMode mode, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(name))
            return new(null, false, []);

        name = name.Trim();
        await _calculations.WaitAsync(token);
        try
        {
            await using var db = await contexts.CreateDbContextAsync(token);
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var anchor = await LatestScans(db, house).Select(scan => (DateTime?)(scan.UpstreamSnapshotUtc ?? scan.DownloadedUtc))
                .FirstOrDefaultAsync(token);
            if (anchor is null)
                return new(null, false, []);

            var window = LocalWindow.Resolve(anchor.Value, lookback, zone);
            var ns = ItemCatalog.NamespacePrefix + house.Region;
            var catalog = RecipeCatalog.CompleteRecipes(db).Where(recipe => recipe.Namespace == ns);
            var titles = await catalog.Select(recipe => new { recipe.RecipeId, recipe.Name }).ToListAsync(token);
            var named = titles.Where(recipe => recipe.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                .Select(recipe => recipe.RecipeId).ToHashSet();
            var names = await db.BattleNetItems.AsNoTracking().Where(item => item.Namespace == ns && item.Locale == ItemCatalog.Locale)
                .Select(item => new { item.ItemId, item.Name }).ToListAsync(token);
            var items = names.Where(item => item.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                .Select(item => item.ItemId).ToHashSet();
            if (named.Count == 0 && items.Count == 0)
                return new(window, false, []);

            var candidates = await catalog.Where(recipe => named.Contains(recipe.RecipeId) || recipe.Items.Any(item => items.Contains(item.ItemId)))
                .Include(recipe => recipe.Items.OrderBy(item => item.Position)).ToListAsync(token);
            var matches = candidates.Where(RecipePricing.Complete).Select(recipe =>
            {
                var matchAll = named.Contains(recipe.RecipeId) || RecipePricing.Ingredients(recipe).Any(item => items.Contains(item.ItemId));
                var kinds = RecipePricing.Outputs(recipe).Where(group => matchAll || group.Any(item => items.Contains(item.ItemId)))
                    .Select(group => group.Key).ToHashSet();
                return (Recipe: recipe, Kinds: kinds);
            }).Where(match => match.Kinds.Count > 0).ToArray();
            if (matches.Length == 0)
                return new(window, false, []);

            var groups = IntradayChartData.Buckets(window, zone, mode);
            var days = LocalWindow.DayGroups(mode);
            var (views, _) = await MaterializeAsync(db, house, matches.Select(match => match.Recipe).ToArray(), groups, false, token);
            await transaction.CommitAsync(token);
            var rows = new List<RecipeScreenerRow>();
            foreach (var (recipe, kinds) in matches)
            {
                token.ThrowIfCancellationRequested();
                for (var index = 0; index < days.Length; index++)
                    foreach (var sell in views[recipe.RecipeId][index].Alternatives)
                        if (sell.BestSameHour is { } best && kinds.Contains(sell.Kind))
                            rows.Add(new(recipe.RecipeId, recipe.Name, sell.Kind, days[index], sell.UsesMidpoint, best));
            }
            return new(window, true, rows.ToArray());
        }
        finally
        {
            _calculations.Release();
        }
    }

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

        var (views, distributions) = await MaterializeAsync(db, house, [recipe], groups, days is not null, token);
        await transaction.CommitAsync(token);
        var auction = days is null ? [] : distributions.ToDictionary(item => item.Key, item =>
            chartData?.BuildView(item.Value, days)
                ?? IntradayChartData.BuildView(item.Value, days, IntradayChartOptions.DefaultMaxPriceBands));
        return new(views[recipeId], auction);
    }

    private async Task<(Dictionary<int, RecipeProfitGroup[]> Views, Dictionary<int, IntradayChartData.HourPrices?[][]> Distributions)>
        MaterializeAsync(AppDbContext db, HouseOption house, BattleNetRecipe[] recipes, IReadOnlyList<UtcSlot[][]> groups,
            bool includeChartDistributions, CancellationToken token)
    {
        var ns = ItemCatalog.NamespacePrefix + house.Region;
        var dependencies = recipes.Select(recipe =>
        {
            var inputs = RecipePricing.Ingredients(recipe).Select(item => item.ItemId).Distinct().Order().ToArray();
            var outputs = RecipePricing.Outputs(recipe).SelectMany(group => group.Select(item => item.ItemId))
                .Distinct().Order().ToArray();
            return (Recipe: recipe, Inputs: inputs, Outputs: outputs, Items: inputs.Union(outputs).ToArray());
        }).ToArray();
        var ids = dependencies.SelectMany(recipe => recipe.Items).Distinct().ToArray();
        var vendor = (await db.BattleNetItems.AsNoTracking().Where(item => item.Namespace == ns
                && item.Locale == ItemCatalog.Locale && ids.Contains(item.ItemId)).ToListAsync(token))
            .ToDictionary(item => item.ItemId, VendorPrices.From);

        var canonical = groups.Select((group, index) =>
        {
            var hours = group.Select(hour => hour.OrderBy(slot => slot.StartUtc).ThenBy(slot => slot.EndUtc).ToArray()).ToArray();
            var key = JsonSerializer.Serialize(hours.Select(hour =>
                hour.Select(slot => new[] { slot.StartUtc.Ticks, slot.EndUtc.Ticks })));
            return (Key: key, Index: index);
        }).OrderBy(group => group.Key, StringComparer.Ordinal).ToArray();
        var groupKeys = canonical.Select(group => group.Key).ToArray();
        var requests = dependencies.Select(request =>
        {
            var identity = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Version = 3,
                Groups = groupKeys,
                Purchases = request.Inputs.Select(id => vendor[id].Purchase),
                Sales = request.Outputs.Select(id => vendor[id].Sell)
            });
            return (request.Recipe, request.Items, Key: Convert.ToHexString(SHA256.HashData(identity)));
        }).ToArray();
        var keys = requests.Select(request => request.Key).Distinct().ToArray();
        var recipeIds = recipes.Select(recipe => recipe.RecipeId).ToArray();
        var saved = await db.RecipeProfitCache.AsNoTracking().Where(view => view.Namespace == ns
                && view.Locale == ItemCatalog.Locale && view.Region == house.Region && view.HouseId == house.HouseId
                && recipeIds.Contains(view.RecipeId) && keys.Contains(view.ViewKey))
            .Select(view => new { view.RecipeId, view.ViewKey, view.ResultJson })
            .ToDictionaryAsync(view => (view.RecipeId, view.ViewKey), view => view.ResultJson, token);

        var missingItems = includeChartDistributions ? ids : requests.Where(request => !saved.ContainsKey((request.Recipe.RecipeId, request.Key)))
            .SelectMany(request => request.Items).Distinct().ToArray();
        Dictionary<int, IntradayChartData.HourPrices?[][]> distributions = [];
        if (missingItems.Length > 0)
        {
            distributions = chartData is null
                ? await IntradayChartData.ReadAsync(db, house, missingItems, groups, token, cache: null)
                : await chartData.ReadAsync(db, house, missingItems, groups, token);
        }
        var intervals = groups.SelectMany(group => group.SelectMany(hour => hour)).OrderBy(slot => slot.StartUtc).ToArray();
        var bounds = MergeIntervals(intervals).ToArray();
        var views = new Dictionary<int, RecipeProfitGroup[]>();
        foreach (var (recipe, recipeItems, key) in requests)
        {
            token.ThrowIfCancellationRequested();
            RecipeProfitGroup[] result;
            if (saved.TryGetValue((recipe.RecipeId, key), out var json))
            {
                result = JsonSerializer.Deserialize<RecipeProfitGroup[]>(json)!;
            }
            else
            {
                result = canonical.Select(group =>
                {
                    var prices = Enumerable.Range(0, 24).Select(hour => recipeItems
                        .Where(id => distributions[id][group.Index][hour] is not null)
                        .ToDictionary(id => id, id => distributions[id][group.Index][hour]!.P5)).ToArray();
                    return Calculate(recipe, vendor, prices, groups[group.Index].Select(hour => hour.Length > 0).ToArray());
                }).ToArray();
                var entry = new RecipeProfitCache
                {
                    Namespace = ns, Locale = recipe.Locale, RecipeId = recipe.RecipeId, Region = house.Region, HouseId = house.HouseId,
                    ViewKey = key, CalculatedUtc = clock.GetUtcNow().UtcDateTime, ResultJson = JsonSerializer.Serialize(result)
                };
                foreach (var id in recipeItems)
                    entry.Items.Add(new() { ItemId = id });
                foreach (var interval in bounds)
                    entry.Intervals.Add(new() { StartUtc = interval.StartUtc, EndUtc = interval.EndUtc });
                db.RecipeProfitCache.Add(entry);
            }

            var ordered = new RecipeProfitGroup[canonical.Length];
            for (var index = 0; index < ordered.Length; index++)
                ordered[canonical[index].Index] = result[index];
            views.Add(recipe.RecipeId, ordered);
        }
        await db.SaveChangesAsync(token);
        return (views, distributions);
    }

    public async Task<RecipeScanCapacity?> GetCapacityAsync(HouseOption house, BattleNetRecipe recipe, CancellationToken token)
    {
        await using var db = await contexts.CreateDbContextAsync(token);
        var required = RecipePricing.Ingredients(recipe).GroupBy(item => item.ItemId)
            .ToDictionary(group => group.Key, group => group.Sum(RecipePricing.Quantity));
        var ids = required.Keys.ToArray();
        var latest = LatestScans(db, house).Take(1);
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
            var profits = revenues.Zip(costs, (revenue, cost) => revenue - cost).ToArray();
            var roi = costs.Zip(profits, (cost, profit) => cost is > 0 ? profit / cost * 100 : null).ToArray();
            var bestHour = Enumerable.Range(0, 24).Where(index => profits[index].HasValue)
                .OrderByDescending(index => profits[index]).Select(index => (int?)index).FirstOrDefault();
            RecipeBestHour? sameHour = null;
            if (bestHour is int chosenHour)
            {
                var vendorOnly = best.Values.All(input => input.Hour is null) && outputs.All(item =>
                    !RecipePricing.UseAuction(Price(chosenHour, item.ItemId) * RecipePricing.AuctionProceeds, vendors[item.ItemId].Sell));
                sameHour = new(chosenHour, RecipePricing.WholeCopper(profits[chosenHour])!.Value, roi[chosenHour], vendorOnly);
            }
            return new RecipeSell(outputs.Key, hour, RecipePricing.WholeCopper(bestRevenue),
                RecipePricing.WholeCopper(bestRevenue - bestCost), inputs.Concat(outputs).Any(item => item.Quantity is null),
                Enumerable.Range(0, 24).Select(index => new RecipeHour(RecipePricing.WholeCopper(costs[index]),
                    RecipePricing.WholeCopper(revenues[index]), RecipePricing.WholeCopper(profits[index]))).ToArray(),
                roi, selectedVendor) { BestSameHour = sameHour };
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

    private static IOrderedQueryable<CommoditySnapshot> LatestScans(AppDbContext db, HouseOption house) =>
        Scans(db, house).OrderByDescending(scan => scan.UpstreamSnapshotUtc ?? scan.DownloadedUtc)
            .ThenByDescending(scan => scan.Id);
}
