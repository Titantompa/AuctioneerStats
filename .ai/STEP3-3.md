# Step 3.3 — Materialize and Refresh the UTC Cache

## Goal

Build and persist the requested UTC grid on demand, reusing the calculations from [Step 3.1](STEP3-1.md) and the table from [Step 3.2](STEP3-2.md). [Step 3](STEP3.md)

## Deliverables

### Service and Registration

Define `IArbitrageAnalyticsService` alongside its implementation in `Services/ArbitrageAnalyticsService.cs`.

```csharp
public interface IArbitrageAnalyticsService
{
    Task<IReadOnlyList<ItemHourlyStatCache>> GetOrMaterializeUtcGridAsync(
        int factionId,
        int itemId,
        int lookbackDays,
        CancellationToken cancellationToken = default);
}
```

Implement the interface in `ArbitrageAnalyticsService`. Inject `IDbContextFactory<AppDbContext>` and pass the cancellation token to async database calls. Register the service in `Program.cs` and inject `IArbitrageAnalyticsService` at call sites.

```csharp
builder.Services.AddScoped<IArbitrageAnalyticsService, ArbitrageAnalyticsService>();
```

### Cache Behavior

- Implement `GetOrMaterializeUtcGridAsync` for a faction, item, and lookback of 7 days, 30 days, or all time (`0`). Use the maximum `ScannedTimestamp` for the requested `(FactionId, ItemId)` as the data version. This is the per-auction observation timestamp. Continue to group snapshots by `LastScannedTimestamp` as defined in Step 3.1.
- Return the stored grid when the item has no auction observation later than its `CacheVersionTimestamp`. A scan that contains only other items, or an observation for the same item in a different faction, leaves the grid current. The item version check is the only `AuctionEntries` query needed on a cache hit.
- For a missing or stale cache, read the requested item history in the window, calculate snapshot and slot statistics, and replace the affected cache rows atomically. Stamp the new rows with the item version from the same read of the data used to calculate them. Concurrent requests for the same key must leave a single, complete grid in SQLite.
- Return an empty grid when the faction and item have no observations or the window has no eligible snapshots. Remove any stale rows for that key when the rebuilt result is empty.
- Materialize or refresh a grid only when an analytics request needs that specific faction, item, and lookback.

### Lookback Windows

- Determine the window from the latest `LastScannedTimestamp` for the selected faction and item when materializing the grid.
- For a 7-day or 30-day window, end at 00:00 UTC on the day after the latest snapshot. For a 24-hour window, end at the next UTC hour boundary after the latest snapshot. For a window without day or hour alignment, end at the latest snapshot timestamp itself.
- Count backward from the end by the full window duration to get the start. Include snapshots whose `LastScannedTimestamp` falls at either endpoint or between them. A snapshot can contribute to multiple windows, including windows that share an endpoint.
- For all time, include every snapshot for the selected faction and item. Keep a materialized window fixed while its cached grid is current.

## SQLite Integration Tests

- Resolve `IArbitrageAnalyticsService` from the app's service scope. With the latest item snapshot on May 8 at 12:00 UTC, verify that the 7-day and 30-day windows end on May 9 at 00:00 UTC. The 7-day window starts on May 2 at 00:00 UTC. Check the start boundary and verify that all time includes older snapshots.
- Check the 24-hour boundary calculation with a latest snapshot on May 8 at 11:20 UTC. The window runs from May 7 at 12:00 UTC to May 8 at 12:00 UTC. Verify that the membership check includes both endpoints, excludes timestamps just outside them, and includes a shared endpoint in both adjacent windows.
- Verify that startup and scan import leave the cache empty before the first analytics request. Verify that the first request populates only its key and that the second returns stored values without rereading the listing history. Use EF Core command interception to distinguish the version query from a history query.
- Add a newer scan with a different item in the same faction, then add a newer observation for the cached item in another faction. Both requests must reuse the original grid without querying the listing history or replacing its rows.
- Import a file that includes an unchanged observation for the selected item and a later observation for another item. Verify that the file-level `LastScannedTimestamp` does not advance the selected item's cache version.
- Import an observation with a later `ScannedTimestamp` for the cached item in the same faction. Verify that the persisted grids stay as written until requested and that each lookback refreshes on its next request with the eligible observations in its window.
- Request the same missing key concurrently and assert that both callers get a complete grid and that the database has one row per slot. Cover a request with no matching snapshots.
