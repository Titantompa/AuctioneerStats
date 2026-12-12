using Core.Data;
using Core.Data.Entities;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

public sealed record HouseOption(string Region, int HouseId, string Name)
{
    public string Key => $"{Region}-{HouseId}";
    public string Label => $"{Name} ({Region.ToUpperInvariant()} · {HouseId})";
    public string ItemUrl(int itemId) => $"/item/{itemId}?region={Uri.EscapeDataString(Region)}&houseId={HouseId}";
}

public sealed record ScreenerRow(ItemLookupMatch Item, ItemStats? Stats);

public sealed record ItemDetails(BattleNetItem Item, string ClassName, string SubclassName,
    HouseOption[] Choices, HouseOption? Selected, ItemStats? Stats, IReadOnlyList<LiquidityLevel> Depth);

public sealed class AuctionBrowser(IDbContextFactory<AppDbContext> contexts, IItemLookupService lookup,
    IArbitrageAnalyticsService analytics)
{
    public async Task<HouseOption[]> GetHousesAsync(CancellationToken token)
    {
        await using var db = await contexts.CreateDbContextAsync(token);
        var houses = await Houses(db.CommoditySnapshots).ToListAsync(token);
        return houses.OrderByDescending(h => h.Name.StartsWith("Alliance", StringComparison.OrdinalIgnoreCase))
            .ThenBy(h => h.Region).ThenBy(h => h.HouseId).ToArray();
    }

    private static IQueryable<HouseOption> Houses(IQueryable<CommoditySnapshot> snapshots) =>
        snapshots.GroupBy(s => new { s.Region, s.HouseId })
            .Select(g => new HouseOption(g.Key.Region, g.Key.HouseId,
                g.OrderByDescending(s => s.Id).First().HouseName));

    public async Task<ScreenerRow[]> SearchAsync(HouseOption house, string name, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(name))
            return [];

        var matches = await lookup.SearchAsync(house.Region, house.HouseId, name, cancellationToken: token);
        if (matches.Count == 0)
            return [];

        var stats = await analytics.GetItemStatsAsync(house.Region, house.HouseId,
            matches.Select(m => m.ItemId).ToArray(), token);
        var byId = stats.ToDictionary(s => s.ItemId);
        return matches.Select(m => new ScreenerRow(m, byId.GetValueOrDefault(m.ItemId))).ToArray();
    }

    public async Task<ItemDetails?> GetItemAsync(int itemId, string? region, int? houseId, CancellationToken token)
    {
        await using var db = await contexts.CreateDbContextAsync(token);
        var snapshots = db.CommoditySnapshots.Where(s => region == null || s.Region == region);
        var observed = snapshots.Where(s => s.Observations.Any(o => o.ItemId == itemId));
        var houses = await Houses(observed).ToListAsync(token);
        if (houses.Count == 0)
            return null;

        var namespaces = houses.Select(h => $"static-forever-{h.Region}").Distinct().ToArray();
        var items = await db.BattleNetItems.AsNoTracking()
            .Where(i => i.ItemId == itemId && i.Locale == "en_GB" && namespaces.Contains(i.Namespace))
            .ToDictionaryAsync(i => i.Namespace, token);
        var choices = houses.Where(h => items.ContainsKey($"static-forever-{h.Region}"))
            .OrderBy(h => h.Region).ThenBy(h => h.HouseId).ToArray();
        if (choices.Length == 0)
            return null;

        HouseOption? selected = null;
        if (houseId is null)
            selected = choices.Length == 1 ? choices[0] : null;
        else
        {
            var requested = choices.Where(h => h.HouseId == houseId).ToArray();
            if (requested.Length == 1)
                selected = requested[0];
            else if (items.Count == 1)
            {
                var market = choices[0].Region;
                var name = await snapshots.Where(s => s.Region == market && s.HouseId == houseId)
                    .OrderByDescending(s => s.Id).Select(s => s.HouseName).FirstOrDefaultAsync(token);
                selected = new HouseOption(market, houseId.Value, name ?? "Auction house");
            }
        }

        var item = items[$"static-forever-{selected?.Region ?? choices[0].Region}"];
        var stats = selected is null ? null :
            await analytics.GetItemStatsAsync(selected.Region, selected.HouseId, itemId, token);
        var depth = selected is null ? [] :
            await analytics.GetLiquidityDepthAsync(selected.Region, selected.HouseId, itemId, token);
        var category = await db.BattleNetItemClasses.AsNoTracking().Include(c => c.Subclasses)
            .SingleOrDefaultAsync(c => c.Namespace == item.Namespace && c.Locale == item.Locale
                && c.ClassId == item.ClassId, token);
        var subtype = category?.Subclasses.SingleOrDefault(s => s.SubclassId == item.SubclassId);
        return new ItemDetails(item, category?.Name ?? $"Class {item.ClassId}",
            subtype?.Name ?? $"Subclass {item.SubclassId}", choices, selected, stats, depth);
    }
}
