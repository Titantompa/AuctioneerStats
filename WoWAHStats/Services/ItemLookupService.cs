using System.Globalization;
using Core.Data;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

public sealed record ItemLookupMatch(int ItemId, string Name, int ClassId, int SubclassId,
    string Quality, int BaseItemLevel, string? IconUrl = null, string? ClassName = null, string? SubclassName = null);

public sealed record CategoryNodeDto(int ClassId, string Label, IReadOnlyList<SubCategoryNodeDto> Subclasses)
{
    public int ItemCount => Subclasses.Sum(subclass => subclass.ItemCount);
}

public sealed record SubCategoryNodeDto(int SubclassId, string Label, IReadOnlyList<CategoryItemRange> Ranges)
{
    public int ItemCount => Ranges.Sum(range => range.Items.Count);
    public bool RequiresRangeSelection => ItemCount > CategoryItemRange.CombinedItemLimit;
}

public sealed record CategoryItemRange(string Label, IReadOnlyList<ItemLookupMatch> Items)
{
    internal const int CombinedItemLimit = 30;
}

public interface IItemLookupService
{
    Task<IReadOnlyList<ItemLookupMatch>> SearchAsync(string region, int houseId, string? name = null,
        int? classId = null, int? subclassId = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CategoryNodeDto>> GetCategoryTreeAsync(string region, int houseId,
        CancellationToken cancellationToken);
}

public sealed class ItemLookupService(IDbContextFactory<AppDbContext> contexts) : IItemLookupService
{
    public async Task<IReadOnlyList<CategoryNodeDto>> GetCategoryTreeAsync(string region, int houseId,
        CancellationToken cancellationToken)
    {
        var matches = await SearchAsync(region, houseId, cancellationToken: cancellationToken);
        var alphabetical = StringComparer.OrdinalIgnoreCase;
        return matches.GroupBy(item => item.ClassId).Select(category => new CategoryNodeDto(category.Key,
                category.First().ClassName ?? $"Class {category.Key}",
                category.GroupBy(item => item.SubclassId).Select(subclass => new SubCategoryNodeDto(subclass.Key,
                        subclass.First().SubclassName ?? $"Subclass {subclass.Key}", CreateRanges(subclass).ToArray()))
                    .OrderBy(subclass => subclass.Label, alphabetical).ThenBy(subclass => subclass.SubclassId).ToArray()))
            .OrderBy(category => category.Label, alphabetical).ThenBy(category => category.ClassId).ToArray();
    }

    private static IEnumerable<CategoryItemRange> CreateRanges(IEnumerable<ItemLookupMatch> items)
    {
        var alphabetical = StringComparer.OrdinalIgnoreCase;
        var initials = items.GroupBy(
                item => item.Name.Length == 0 ? "#" : StringInfo.GetNextTextElement(item.Name).ToUpperInvariant(), alphabetical)
            .OrderBy(group => group.Key, alphabetical);

        string? firstInitial = null;
        var lastInitial = "";
        var rangeItems = new List<ItemLookupMatch>();
        foreach (var initial in initials)
        {
            if (firstInitial is not null && rangeItems.Count + initial.Count() > CategoryItemRange.CombinedItemLimit)
            {
                yield return BuildRange(firstInitial, lastInitial, rangeItems);
                firstInitial = null;
                rangeItems = [];
            }

            firstInitial ??= initial.Key;
            lastInitial = initial.Key;
            rangeItems.AddRange(initial);
        }

        if (firstInitial is not null)
            yield return BuildRange(firstInitial, lastInitial, rangeItems);
    }

    private static CategoryItemRange BuildRange(string first, string last, IEnumerable<ItemLookupMatch> items) =>
        new(first == last ? first : $"{first}–{last}",
            items.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.ItemId).ToArray());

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
