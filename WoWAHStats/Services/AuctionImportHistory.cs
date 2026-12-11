using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Services;

internal sealed class AuctionImportHistory(IDbContextFactory<AppDbContext> contexts, TimeProvider clock)
{
    public const int PageSize = 50;

    public async Task<HistoryPage> ReadAsync(int page, CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-30);
        var offset = (page - 1L) * PageSize;
        if (offset > int.MaxValue)
        {
            return new HistoryPage([], false);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var cycles = await db.AuctionImportCycles.AsNoTracking()
            .Where(cycle => cycle.StartedUtc >= cutoff)
            .OrderByDescending(cycle => cycle.StartedUtc).ThenByDescending(cycle => cycle.Id)
            .Skip((int)offset).Take(PageSize + 1)
            .Include(cycle => cycle.Houses.OrderBy(house => house.Id))
            .ToListAsync(cancellationToken);
        return new HistoryPage(cycles.Take(PageSize).ToArray(), cycles.Count > PageSize);
    }

    public sealed record HistoryPage(IReadOnlyList<AuctionImportCycle> Cycles, bool HasOlder);
}
