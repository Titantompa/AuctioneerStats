# Step 3.3 — Materialize and Refresh the UTC Cache

## Goal

Purge stale item statistics on import. Calculate and save each requested result on demand using [Step 3.1](STEP3-1.md) and the caches from [Step 3.2](STEP3-2.md). [Step 3](STEP3.md)

## Deliverables

### Service and Registration

Define `IArbitrageAnalyticsService` alongside its implementation in `Services/ArbitrageAnalyticsService.cs`. Support statistics over dated UTC slots of any duration and screener summaries over UTC lookbacks or supplied UTC bounds. Each request supplies an auction house (`Region`, `HouseId`), item ID, and cancellation token. Look up the row by region, house ID, item ID, and UTC bounds in the table for the requested result. Return statistics for intervals with eligible observations.

Implement the interface in `ArbitrageAnalyticsService`. Inject `IDbContextFactory<AppDbContext>` and pass the cancellation token to async database calls. Register the service in `Program.cs` and inject `IArbitrageAnalyticsService` at call sites.

```csharp
builder.Services.AddScoped<IArbitrageAnalyticsService, ArbitrageAnalyticsService>();
```

### Cache Behavior

- Select eligible `CommodityObservation` rows for the selected auction house and item. Treat each stored `CommoditySnapshot` independently and use `UpstreamSnapshotUtc` when available and `DownloadedUtc` otherwise, as defined in [Step 3.1](STEP3-1.md).
- When the requested whole-slot statistics are missing, read the scan history for the slot, calculate its statistics, and save the final whole-copper prices and supply figures in `ItemTimeSlotStatCache`. Use the same calculation for every slot duration.
- When the requested screener result is missing, group the included snapshots by UTC clock hour and calculate the hourly P5 values using unrounded decimal prices. Calculate the extrema and spread, then save the rounded extrema and calculated percentage in `ScreenerSlotStatCache` for the lookback's UTC bounds. The subslots used in this calculation are materialized only if separately requested. [Spread calculation](STEP3-4.md#item-analytics)
- Return the same final values on the first request and later cache hits.
- During import, purge cache entries whose observation sets change when an eligible observation arrives. Use timestamp membership and listing eligibility to invalidate entries. Calculate replacement statistics on demand. Check observations at older, equal, and newer timestamps. Whole-slot statistics use the start-inclusive, end-exclusive rule from Step 3.1. Screener statistics use the lookback membership rule below. Apply each table's rule independently, including when entries share identical keys. An observation for another auction house or item leaves this house and item's caches current. Include the purges in the import transaction so a failed import rolls back both the observations and the purges.
- During retention cleanup, use those same membership and eligibility rules to purge cache entries affected by snapshot expiry. Purge any remaining entries for a house when its last snapshot expires, in the same transaction. [Retention cleanup](STEP3-2.md#downloaded-data-cleanup)
- Keep still-valid entries indefinitely, including entries for earlier lookback bounds when a newer observation advances the anchor. Requests with different resolved UTC bounds use a different key.
- Coordinate cache writes with imports so a concurrent request cannot recreate stale entries after the purge. Concurrent requests for the same result and key must leave one row in that table.
- Return no statistics for a slot or window with no eligible snapshots. Materialize entries only when requested.

### Lookback Windows

- Anchor the lookback on the latest eligible snapshot's resolved UTC time for the selected auction house and item. Only a newer eligible snapshot time can advance that anchor. A late observation can still change the statistics within the applicable intervals.
- Keep the existing UTC alignment for a UTC lookback. For 7 days or 30 days, end at 00:00 UTC on the day after the latest snapshot. For a 24-hour window, end at the next UTC hour boundary after the latest snapshot. For a window without day or hour alignment, end at the latest snapshot timestamp itself. Count backward from the end by the full duration.
- For a browser-local lookback, use the UTC boundaries supplied by [Step 3.9](STEP3-9.md). For all time, include every eligible snapshot for the selected auction house and item. Use the earliest and latest eligible snapshot times as the UTC bounds of an all-time summary.
- Include both endpoints when checking membership in a lookback window. See [Step 3.1](STEP3-1.md) for the separate decision on assigning shared boundaries between adjacent slots.

## SQLite Integration Tests

- Resolve `IArbitrageAnalyticsService` from the app's service scope. With the latest item snapshot on May 8 at 12:00 UTC, verify that the 7-day and 30-day windows end on May 9 at 00:00 UTC. The 7-day window starts on May 2 at 00:00 UTC. Check the start boundary and verify that all time includes older snapshots.
- Check the 24-hour UTC boundary calculation with a latest snapshot on May 8 at 11:20 UTC. Verify that the window runs from May 7 at 12:00 UTC to May 8 at 12:00 UTC. Verify that lookback membership includes both endpoints and excludes timestamps just outside them.
- Verify that startup and snapshot import leave both caches empty before the first analytics request. Request hourly slots and verify that only the requested slots with observations are saved in `ItemTimeSlotStatCache`. Request 7-day and 30-day summaries for the same item and verify that each adds a row to `ScreenerSlotStatCache`. Request whole-slot statistics for one of those windows and verify that both tables have a row for that key and later requests return the saved values.
- Import a newer snapshot with a different item in the same auction house, then import a newer observation for the cached item in another auction house. Verify that both imports leave the original rows available for reuse.
- Import a snapshot whose resolved UTC time falls inside a cached slot and a cached lookback without advancing the lookback anchor. Verify that both affected entries are purged at import and that the next requests reflect the additional snapshot.
- For entries with identical keys, import an eligible observation at their shared end and verify that the screener entry is purged and the whole-slot entry is still available.
- Import a newer observation for the cached item in the same auction house. Verify that stale entries are purged during import and that the next request rebuilds the statistics with the updated lookback anchor.
- Request the same missing result concurrently and verify one row per key in its table. Include concurrent requests for whole-slot statistics and a screener result with identical bounds. Verify that each table contains its result. Cover an import overlapping cache materialization, a failed import leaving the prior cache entries intact, and a request with no matching snapshots.
