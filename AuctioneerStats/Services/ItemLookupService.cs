using AuctioneerStats.Data;
using AuctioneerStats.Services.Models;
using Microsoft.EntityFrameworkCore;

namespace AuctioneerStats.Services;

public interface IItemLookupService
{
    Task<IReadOnlyList<ItemLookupMatch>> FindItemsAsync(int factionId, string? name = null,
        string? itemClass = null, string? subClass = null,
        CancellationToken cancellationToken = default);
}

public sealed class ItemLookupService(IDbContextFactory<AppDbContext> contextFactory) : IItemLookupService
{
    public async Task<IReadOnlyList<ItemLookupMatch>> FindItemsAsync(int factionId, string? name = null,
        string? itemClass = null, string? subClass = null, CancellationToken cancellationToken = default)
    {
        if (subClass is not null && string.IsNullOrWhiteSpace(itemClass))
        {
            throw new ArgumentException("A subclass filter requires its parent class.", nameof(subClass));
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var items = context.ItemData.AsNoTracking().Where(item => context.AuctionEntries.Any(entry =>
            entry.ItemDataId == item.ItemId && entry.ItemId == item.ItemId && entry.FactionId == factionId));
        if (itemClass is not null)
        {
            items = items.Where(item => item.Class == itemClass);
        }

        if (subClass is not null)
        {
            items = items.Where(item => item.SubClass == subClass);
        }

        var matches = await items
            .Select(item => new ItemLookupMatch(item.ItemId, item.Name, item.Class, item.SubClass, item.Quality))
            .ToArrayAsync(cancellationToken);

        // Match names in .NET so case-insensitive searches also work for non-ASCII item names.
        return matches.Where(item => string.IsNullOrEmpty(name) ||
                item.ItemName.Contains(name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.ItemName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ItemId)
            .ToArray();
    }
}
