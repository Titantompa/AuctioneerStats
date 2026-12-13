using Core.Data;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

public sealed record ItemLookupMatch(int ItemId, string Name, int ClassId, int SubclassId,
    string Quality, int BaseItemLevel, string? IconUrl = null, string? ClassName = null, string? SubclassName = null);

public interface IItemLookupService
{
    Task<IReadOnlyList<ItemLookupMatch>> SearchAsync(string region, int houseId, string? name = null,
        int? classId = null, int? subclassId = null, CancellationToken cancellationToken = default);
}

public sealed class ItemLookupService(IDbContextFactory<AppDbContext> contexts) : IItemLookupService
{
    public async Task<IReadOnlyList<ItemLookupMatch>> SearchAsync(string region, int houseId, string? name = null,
        int? classId = null, int? subclassId = null, CancellationToken cancellationToken = default)
    {
        if (subclassId.HasValue && !classId.HasValue)
            throw new ArgumentException("A class ID is required when filtering by subclass.", nameof(subclassId));

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var observedItemIds = db.CommoditySnapshots
            .Where(snapshot => snapshot.Region == region && snapshot.HouseId == houseId)
            .SelectMany(snapshot => snapshot.Observations)
            .Select(observation => observation.ItemId);
        var itemNamespace = ItemCatalog.NamespacePrefix + region;
        var items = db.BattleNetItems
            .Where(item => item.Namespace == itemNamespace && item.Locale == ItemCatalog.Locale
                && observedItemIds.Contains(item.ItemId));
        if (classId.HasValue)
            items = items.Where(item => item.ClassId == classId.Value);
        if (subclassId.HasValue)
            items = items.Where(item => item.SubclassId == subclassId.Value);

        var matches = await ItemCatalog.WithDisplayData(db, items.OrderBy(item => item.ItemId))
            .Select(display => new ItemLookupMatch(display.Item.ItemId, display.Item.Name, display.Item.ClassId,
                display.Item.SubclassId, display.Item.Quality, display.Item.BaseItemLevel, display.IconUrl,
                display.ClassName, display.SubclassName))
            .ToListAsync(cancellationToken);

        // OrdinalIgnoreCase handles non-ASCII names and treats SQL wildcard characters literally.
        return string.IsNullOrEmpty(name)
            ? matches
            : matches.FindAll(item => item.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
    }
}
