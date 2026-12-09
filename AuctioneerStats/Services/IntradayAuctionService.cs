using AuctioneerStats.Data;
using AuctioneerStats.Services.Models;
using Microsoft.EntityFrameworkCore;

namespace AuctioneerStats.Services;

public sealed class IntradayAuctionService(IDbContextFactory<AppDbContext> contextFactory)
{
    public async Task<(DateTime Earliest, DateTime Latest)?> GetCoverageBoundsAsync(int factionId,
        CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var bounds = await DatedCoverage(db, factionId).GroupBy(_ => 1)
            .Select(scans => new { Earliest = scans.Min(scan => scan.Time), Latest = scans.Max(scan => scan.Time) })
            .SingleOrDefaultAsync(cancellationToken);
        return bounds is null ? null : (bounds.Earliest, bounds.Latest);
    }

    public async Task<IntradayHourDistribution[]> GetDistributionsAsync(int factionId, int itemId,
        IReadOnlyList<UtcStatisticsSlot[]> hourlySlots, CancellationToken cancellationToken = default)
    {
        var hours = hourlySlots.Select(_ => new IntradayHourDistribution()).ToArray();
        var slots = hourlySlots.SelectMany((hour, index) => hour.Select(slot => (Bounds: slot, HourIndex: index)))
            .OrderBy(slot => slot.Bounds.StartUtc).ToArray();
        if (slots.Length == 0)
        {
            return hours;
        }

        var startUtc = slots[0].Bounds.StartUtc;
        var endUtc = slots[^1].Bounds.EndUtc;
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var eligible = db.AuctionEntries.Where(entry => entry.FactionId == factionId && entry.ItemId == itemId &&
            entry.BuyoutPrice > 0 && entry.Quantity > 0);
        var rows = from scan in DatedCoverage(db, factionId)
                   where scan.Time >= startUtc && scan.Time < endUtc
                   join entry in eligible on scan.FileId equals entry.ImportedFileId into listings
                   from entry in listings.DefaultIfEmpty()
                   orderby scan.Time, scan.FileId
                   select new { scan.FileId, scan.Time, Buyout = (long?)entry.BuyoutPrice, Quantity = (int?)entry.Quantity };

        var slotIndex = 0;
        int? lastFileId = null;
        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            while (slotIndex < slots.Length && row.Time >= slots[slotIndex].Bounds.EndUtc)
            {
                slotIndex++;
            }
            if (slotIndex == slots.Length)
            {
                break;
            }

            var slot = slots[slotIndex];
            if (row.Time < slot.Bounds.StartUtc)
            {
                continue;
            }

            var distribution = hours[slot.HourIndex];
            if (lastFileId != row.FileId)
            {
                distribution.AddSnapshot();
                lastFileId = row.FileId;
            }
            if (row.Buyout is { } buyout && row.Quantity is { } quantity)
            {
                distribution.AddListing(buyout, quantity);
            }
        }
        return hours;
    }

    private static IQueryable<DatedScan> DatedCoverage(AppDbContext db, int factionId) => db.FactionScanCoverages
        .Where(coverage => coverage.FactionId == factionId && coverage.ImportedFile.Succeeded &&
            coverage.ImportedFile.LatestScannedAt.HasValue)
        .Select(coverage => new DatedScan
        {
            FileId = coverage.ImportedFileId,
            Time = coverage.ImportedFile.LatestScannedAt!.Value
        });

    private sealed class DatedScan
    {
        public int FileId { get; init; }
        public DateTime Time { get; init; }
    }
}
