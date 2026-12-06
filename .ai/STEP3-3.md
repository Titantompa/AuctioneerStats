# Step 3.3 — Materialize and Refresh the UTC Cache

## Goal

Purge stale statistics on import. Build and persist the requested UTC intervals on demand, reusing the calculations from [Step 3.1](STEP3-1.md) and the table from [Step 3.2](STEP3-2.md). [Step 3](STEP3.md)

## Deliverables

### Service and Registration

Define `IArbitrageAnalyticsService` alongside its implementation in `Services/ArbitrageAnalyticsService.cs`. The statistics request accepts a faction, item, the requested UTC intervals, and a cancellation token. Return statistics for the requested intervals with observations. Resolve the cache representation in [Step 3.2](STEP3-2.md) before defining the result type.

Implement the interface in `ArbitrageAnalyticsService`. Inject `IDbContextFactory<AppDbContext>` and pass the cancellation token to async database calls. Register the service in `Program.cs` and inject `IArbitrageAnalyticsService` at call sites.

```csharp
builder.Services.AddScoped<IArbitrageAnalyticsService, ArbitrageAnalyticsService>();
```

### Cache Behavior

- Select observations by `AuctionEntry.LastScannedTimestamp`, the UTC scan time copied from `ImportedFile.LatestScannedAt`. Build one snapshot per `ImportedFileId` for the selected faction and item as defined in [Step 3.1](STEP3-1.md).
- During a successful import, purge cache entries whose input changes. Cover observations at older, equal, and newer timestamps. A changed observation for another faction or item leaves this pair's cache current. Include the purge in the import transaction so a failed import rolls back both the observations and the purge.
- Use cached statistics for current intervals. For missing intervals, read the requested history, calculate the statistics, and persist the results on demand. Coordinate cache writes with imports so a concurrent request cannot recreate stale entries after the purge. Concurrent requests for the same key must leave a single result per interval in SQLite.
- Return no statistics for an interval with no eligible snapshots. Materialize statistics only when requested.

### Lookback Windows

- Anchor the lookback on the latest `LastScannedTimestamp` for the selected faction and item. Only a newer file scan time can advance that anchor. A late observation can still change the statistics within the applicable intervals.
- Keep the existing UTC alignment for a UTC lookback. For 7 days or 30 days, end at 00:00 UTC on the day after the latest snapshot. For a 24-hour window, end at the next UTC hour boundary after the latest snapshot. For a window without day or hour alignment, end at the latest snapshot timestamp itself. Count backward from the end by the full duration.
- For a browser-local lookback, use the UTC boundaries supplied by [Step 3.8](STEP3-8.md). For all time, include every snapshot for the selected faction and item.
- Include both endpoints when checking membership in a lookback window. See [Step 3.1](STEP3-1.md) for the separate decision on assigning shared boundaries between adjacent slots.

## SQLite Integration Tests

- Resolve `IArbitrageAnalyticsService` from the app's service scope. With the latest item snapshot on May 8 at 12:00 UTC, verify that the 7-day and 30-day windows end on May 9 at 00:00 UTC. The 7-day window starts on May 2 at 00:00 UTC. Check the start boundary and verify that all time includes older snapshots.
- Check the 24-hour UTC boundary calculation with a latest snapshot on May 8 at 11:20 UTC. Verify that the window runs from May 7 at 12:00 UTC to May 8 at 12:00 UTC. Verify that lookback membership includes both endpoints and excludes timestamps just outside them.
- Verify that startup and scan import leave the cache empty before the first analytics request. Verify that the first request populates only the requested intervals and the second produces the same analytics using the cache.
- Add a newer scan with a different item in the same faction, then add a newer observation for the cached item in another faction. Verify that both imports leave the original cached entries available for reuse.
- Import a file whose scan time falls inside a cached interval without advancing the lookback anchor. Verify that the affected entry is purged at import and that the next request reflects the additional snapshot.
- Import a newer observation for the cached item in the same faction. Verify that stale entries are purged during import and that the next request rebuilds the statistics with the updated lookback anchor.
- Request the same missing key concurrently and verify one result per interval. Cover an import overlapping cache materialization, a failed import leaving the prior cache intact, and a request with no matching snapshots.

## Review Decisions

- Define which cached intervals to purge when a newer observation advances the lookback anchor, including intervals whose own observations still match.
