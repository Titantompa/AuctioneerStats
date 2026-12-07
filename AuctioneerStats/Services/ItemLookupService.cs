using AuctioneerStats.Data;
using AuctioneerStats.Services.Models;
using Microsoft.EntityFrameworkCore;

namespace AuctioneerStats.Services;

public interface IItemLookupService
{
    Task<IReadOnlyList<ItemLookupMatch>> FindItemsAsync(int factionId, string? name = null, int? itemType = null,
        int? itemSubType = null, CancellationToken cancellationToken = default);
}

public sealed class ItemLookupService(IDbContextFactory<AppDbContext> contextFactory) : IItemLookupService
{
    public async Task<IReadOnlyList<ItemLookupMatch>> FindItemsAsync(int factionId, string? name = null,
        int? itemType = null, int? itemSubType = null, CancellationToken cancellationToken = default)
    {
        if (itemSubType.HasValue && !itemType.HasValue)
        {
            throw new ArgumentException("A subclass filter requires its parent class.", nameof(itemSubType));
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var entries = context.AuctionEntries.AsNoTracking().Where(entry => entry.FactionId == factionId);
        if (itemType is { } selectedType)
        {
            entries = entries.Where(entry => entry.ItemType == selectedType);
        }

        if (itemSubType is { } selectedSubType)
        {
            entries = entries.Where(entry => entry.ItemSubType == selectedSubType);
        }

        var metadata = await entries.GroupBy(entry => new ItemLookupMatch(
                entry.ItemId, entry.ItemName, entry.ItemType, entry.ItemSubType))
            .Select(group => new { Match = group.Key, LastSeenUtc = group.Max(entry => entry.LastScannedTimestamp) })
            .ToArrayAsync(cancellationToken);

        // Match names in .NET so case-insensitive searches also work for non-ASCII item names.
        return metadata.Where(item => string.IsNullOrEmpty(name) ||
                item.Match.ItemName.Contains(name, StringComparison.OrdinalIgnoreCase))
            .GroupBy(item => item.Match.ItemId)
            .Select(item => item.OrderByDescending(variant => variant.LastSeenUtc)
                .ThenBy(variant => variant.Match.ItemName, StringComparer.Ordinal)
                .ThenBy(variant => variant.Match.ItemType)
                .ThenBy(variant => variant.Match.ItemSubType)
                .First().Match)
            .OrderBy(item => item.ItemName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ItemId)
            .ToArray();
    }
}
