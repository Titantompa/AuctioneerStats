using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Core.Data;

public static class AuctionStatisticsInvalidation
{
    public static Task ForImportAsync(AppDbContext db, CommoditySnapshot snapshot, CancellationToken cancellationToken) =>
        PurgeAsync(
            db.CommoditySnapshots.Where(saved => saved.Id == snapshot.Id),
            db.ItemTimeSlotStatCache.Where(slot => slot.Region == snapshot.Region && slot.HouseId == snapshot.HouseId),
            db.ScreenerSlotStatCache.Where(slot => slot.Region == snapshot.Region && slot.HouseId == snapshot.HouseId),
            db.RecipeProfitCache.Where(view => view.Region == snapshot.Region && view.HouseId == snapshot.HouseId),
            cancellationToken);

    public static Task ForExpiryAsync(AppDbContext db, IQueryable<CommoditySnapshot> expiringSnapshots,
        CancellationToken cancellationToken) =>
        PurgeAsync(expiringSnapshots, db.ItemTimeSlotStatCache, db.ScreenerSlotStatCache, db.RecipeProfitCache,
            cancellationToken);

    // The caller keeps the snapshot change and both deletes in the same write transaction.
    private static async Task PurgeAsync(IQueryable<CommoditySnapshot> snapshots,
        IQueryable<ItemTimeSlotStatCache> itemSlots, IQueryable<ScreenerSlotStatCache> screenerSlots,
        IQueryable<RecipeProfitCache> recipeViews,
        CancellationToken cancellationToken)
    {
        await itemSlots.Where(slot => snapshots.Any(snapshot =>
            snapshot.Region == slot.Region && snapshot.HouseId == slot.HouseId
            && (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) >= slot.StartUtc
            && (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) < slot.EndUtc
            && snapshot.Observations.Any(level =>
                level.ItemId == slot.ItemId && level.UnitPriceCopper > 0 && level.Quantity > 0)))
            .ExecuteDeleteAsync(cancellationToken);

        await recipeViews.Where(view => snapshots.Any(snapshot =>
            snapshot.Region == view.Region && snapshot.HouseId == view.HouseId
            && view.Intervals.Any(interval =>
                (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) >= interval.StartUtc
                && (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) < interval.EndUtc)
            && snapshot.Observations.Any(level => level.UnitPriceCopper > 0 && level.Quantity > 0
                && view.Items.Any(item => item.ItemId == level.ItemId))))
            .ExecuteDeleteAsync(cancellationToken);

        await screenerSlots.Where(slot => snapshots.Any(snapshot =>
            snapshot.Region == slot.Region && snapshot.HouseId == slot.HouseId
            && (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) >= slot.StartUtc
            && (snapshot.UpstreamSnapshotUtc ?? snapshot.DownloadedUtc) <= slot.EndUtc
            && snapshot.Observations.Any(level =>
                level.ItemId == slot.ItemId && level.UnitPriceCopper > 0 && level.Quantity > 0)))
            .ExecuteDeleteAsync(cancellationToken);
    }
}
