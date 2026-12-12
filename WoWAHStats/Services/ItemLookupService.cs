using Core.Data;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

public sealed record ItemLookupMatch(int ItemId, string Name, int ClassId, int SubclassId, string? SubclassName = null);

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
        var itemNamespace = $"static-forever-{region}";
        var items = db.BattleNetItems
            .Where(item => item.Namespace == itemNamespace && item.Locale == "en_GB"
                && observedItemIds.Contains(item.ItemId));
        if (classId.HasValue)
            items = items.Where(item => item.ClassId == classId.Value);
        if (subclassId.HasValue)
            items = items.Where(item => item.SubclassId == subclassId.Value);

        var matches = await items.OrderBy(item => item.ItemId)
            .Select(item => new ItemLookupMatch(item.ItemId, item.Name, item.ClassId, item.SubclassId,
                db.BattleNetItemSubclasses.Where(s => s.Namespace == item.Namespace && s.Locale == item.Locale
                    && s.ClassId == item.ClassId && s.SubclassId == item.SubclassId)
                    .Select(s => s.Name).FirstOrDefault()))
            .ToListAsync(cancellationToken);

        // OrdinalIgnoreCase handles non-ASCII names and treats SQL wildcard characters literally.
        return string.IsNullOrEmpty(name)
            ? matches
            : matches.FindAll(item => item.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
    }
}
