# Step 3.3 — Materialize and Refresh the UTC Cache

## Goal

Purge stale item statistics on import. Calculate and save each requested result on demand using [Step 3.1](STEP3-1.md) and the timeslot cache from [Step 3.2](STEP3-2.md). [Step 3](STEP3.md)

## Deliverables

### Service and Registration

Define `IArbitrageAnalyticsService` alongside its implementation in `Services/ArbitrageAnalyticsService.cs`. Support statistics over dated UTC slots of any duration and screener summaries over resolved lookback bounds. Each request supplies a faction, item, and cancellation token. Find the cache row by faction, item, and UTC bounds and read the fields for the requested statistic. Return results with observations.

Implement the interface in `ArbitrageAnalyticsService`. Inject `IDbContextFactory<AppDbContext>` and pass the cancellation token to async database calls. Register the service in `Program.cs` and inject `IArbitrageAnalyticsService` at call sites.

```csharp
builder.Services.AddScoped<IArbitrageAnalyticsService, ArbitrageAnalyticsService>();
```

### Cache Behavior

- Select observations by `AuctionEntry.LastScannedTimestamp`, the UTC scan time copied from `ImportedFile.LatestScannedAt`. Build one snapshot per `ImportedFileId` for the selected faction and item as defined in [Step 3.1](STEP3-1.md).
- When the requested whole-slot statistics are missing, read the scan history for the slot, calculate its statistics, and save the final whole-copper prices and supply figures. Use the same calculation for every slot duration.
- When the requested screener result is missing, calculate the hourly P5 values for the lookback from scan history using unrounded decimal prices. Calculate the extrema and spread, then save the rounded extrema and calculated percentage on the row for the lookback's UTC bounds. The subslots used in this calculation are materialized only if separately requested. [Spread calculation](STEP3-4.md#item-analytics)
- Save each requested result in its fields, preserving any other populated fields for the same key. Return the same final values on the first request and later hits.
- During a successful import, purge a row if an eligible observation changes any result populated on that row. Check observations at older, equal, and newer timestamps using the membership rule for each populated result. Whole-slot statistics use the start-inclusive, end-exclusive rule from Step 3.1. Screener statistics use the lookback membership rule below. A changed observation for another faction or item leaves this pair's cache current. Include the purge in the import transaction so a failed import rolls back both the observations and the purge.
- Coordinate cache writes with imports so a concurrent request cannot recreate stale entries after the purge. Concurrent requests for the same key must leave one SQLite row and preserve all successfully calculated fields.
- Return no statistics for a slot or window with no eligible snapshots. Materialize entries only when requested.

### Lookback Windows

- Anchor the lookback on the latest `LastScannedTimestamp` for the selected faction and item. Only a newer file scan time can advance that anchor. A late observation can still change the statistics within the applicable intervals.
- Keep the existing UTC alignment for a UTC lookback. For 7 days or 30 days, end at 00:00 UTC on the day after the latest snapshot. For a 24-hour window, end at the next UTC hour boundary after the latest snapshot. For a window without day or hour alignment, end at the latest snapshot timestamp itself. Count backward from the end by the full duration.
- For a browser-local lookback, use the UTC boundaries supplied by [Step 3.8](STEP3-8.md). For all time, include every eligible snapshot for the selected faction and item. Use the earliest and latest eligible snapshot times as the UTC bounds of an all-time summary.
- Include both endpoints when checking membership in a lookback window. See [Step 3.1](STEP3-1.md) for the separate decision on assigning shared boundaries between adjacent slots.

## SQLite Integration Tests

- Resolve `IArbitrageAnalyticsService` from the app's service scope. With the latest item snapshot on May 8 at 12:00 UTC, verify that the 7-day and 30-day windows end on May 9 at 00:00 UTC. The 7-day window starts on May 2 at 00:00 UTC. Check the start boundary and verify that all time includes older snapshots.
- Check the 24-hour UTC boundary calculation with a latest snapshot on May 8 at 11:20 UTC. Verify that the window runs from May 7 at 12:00 UTC to May 8 at 12:00 UTC. Verify that lookback membership includes both endpoints and excludes timestamps just outside them.
- Verify that startup and scan import leave the cache empty before the first analytics request. Request hourly slots and verify that only the requested slots with observations are saved. Request 7-day and 30-day screener summaries for the same item and verify that each adds one row to the same table. For one of those windows, request statistics over the whole slot and verify that both results coexist on one row and that later requests return the originally saved values.
- Add a newer scan with a different item in the same faction, then add a newer observation for the cached item in another faction. Verify that both imports leave the original rows available for reuse.
- Import a file whose scan time falls inside a cached slot and a cached lookback without advancing the lookback anchor. Verify that both affected entries are purged at import and that the next requests reflect the additional snapshot.
- Import a newer observation for the cached item in the same faction. Verify that stale entries are purged during import and that the next request rebuilds the statistics with the updated lookback anchor.
- Request the same missing key concurrently and verify one row per key. Include concurrent requests for whole-slot statistics and a screener result with identical bounds. Verify that the row contains both. Cover an import overlapping cache materialization, a failed import leaving the prior cache intact, and a request with no matching snapshots.

## Review Decisions

- Decide whether to evict still-valid entries for previous lookback bounds when a newer observation advances the anchor. A request with different UTC bounds uses a different key.
