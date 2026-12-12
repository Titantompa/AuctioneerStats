# Step 3.2 — Add the SQLite Cache Schema

## Goal

Add a durable auction house table and separate SQLite caches for whole-slot item statistics and screener summaries. Each cache table uses one row per auction house, item, and exact pair of UTC bounds, regardless of duration. Identify an auction house by `(Region, HouseId)`, as in [Step 3.1](STEP3-1.md#review-decisions). This milestone covers the schema and startup verification. [Step 3](STEP3.md)

## Review Decisions

- Use a durable `AuctionHouses` table with primary key `(Region, HouseId)`. House foreign keys restrict deletion while any dependent row remains. The existing snapshot foreign key cascades to observations when a snapshot expires.
- Retention cleanup removes a house after its last retained snapshot expires and all other rows with a foreign key to that house are gone. A house is currently available when it has at least one retained commodity snapshot.
- Auction-house index entries and import attempts keep their own retention schedules and can outlive the house row. They do not have foreign keys to `AuctionHouses`.

## Deliverables

### Files to Create or Update

1. **`Core/Data/Entities/ItemTimeSlotStatCache.cs`**
   - `Id` (`long` primary key), `Region` (`string`), `HouseId` (`int`), and `ItemId` (`int`).
   - Store `StartUtc` and `EndUtc` as `DateTime` values. Use the actual bounds supplied or resolved for the request, including any difference in duration caused by a daylight saving transition. [Lookback windows](STEP3-3.md#lookback-windows)
   - Store the final minimum, P5, P25, and median unit prices as whole copper (`long`), `SnapshotCount` (`int`), and `AvgListedUnits` (`double`). Use the Step 3.1 calculation for any duration. [UTC slot statistics](STEP3-1.md#utc-slot-statistics)
2. **`Core/Data/Entities/ScreenerSlotStatCache.cs`**
   - Use the same types for `Id`, `Region`, `HouseId`, `ItemId`, `StartUtc`, and `EndUtc`. Store the actual resolved UTC lookback bounds.
   - Store the lowest and highest hourly P5 as whole copper (`long`) and the calculated spread percentage (`decimal?`). Calculate the spread from unrounded hourly prices before storing the final values. A `null` spread means the percentage is unavailable. [Screener analytics](STEP3-4.md#item-analytics)
3. **`Core/Data/AppDbContext.cs`**
   - Add `Core/Data/Entities/AuctionHouse.cs` with `Region` (`string`) and `HouseId` (`int`). Expose the house and cache entities through their own `DbSet` properties.
   - Configure `ON DELETE RESTRICT` foreign keys on `(Region, HouseId)` from `CommoditySnapshots` and both cache tables to `AuctionHouses`. Configure a unique index on `(Region, HouseId, ItemId, StartUtc, EndUtc)` for each cache table.
   - Reuse the existing UTC conversion for both bounds on each entity so SQLite reads restore `DateTimeKind.Utc`.
4. **EF Core migration**
   - Add one migration, `AddAuctionStatisticsCaches`, after `20261212063022_UseSharedBattleNetMedia`. Create `AuctionHouses` and backfill the distinct `(Region, HouseId)` pairs from `CommoditySnapshots` before enforcing the snapshot foreign key. Create both cache tables in their final shape and update `Core/Data/Migrations/AppDbContextModelSnapshot.cs`.
   - Apply the migration in place through app startup. Preserve existing auction, import, and catalog data under the [database migration policy](CONTEXT.md#database-replacement-policy). Use a temporary database to exercise a startup with the migration pending.
5. **`Importer/BattleNetAuctionWorker.cs`**
   - Ensure the auction house row exists as part of the same transaction that saves a new snapshot. Repeated imports for the same pair reuse the house row.
6. **Downloaded data cleanup**
   - After deleting expired records, delete houses whose last snapshot has expired and that have no remaining foreign key references. Run this check in the same cleanup transaction and repeat it on later runs so a house can be removed after its final reference expires.
   - In [Step 3.3](STEP3-3.md), invalidate cache rows affected by snapshot expiry in the cleanup transaction before checking for unreferenced houses. When the last snapshot expires, all cached results for that house are stale.

Run from the repository root to generate the migration.

```powershell
dotnet ef migrations add AddAuctionStatisticsCaches --project Core/Core.csproj --startup-project WoWAHStats/WoWAHStats.csproj --output-dir Data/Migrations
```

## xUnit Test Cases

- In migrated SQLite with foreign keys enabled, round-trip both entities with identical keys. Verify that both bounds have `DateTimeKind.Utc`, that the exact supplied timestamps survive a clock change, and that the screener spread preserves fractional values and can be null.
- Verify that each table rejects a duplicate composite key. Verify that one-hour, seven-day, and thirty-day slots can share an end, that slots with different ends can share a start, and that the same bounds can coexist across items, across houses in one region, and for the same house ID in different regions.
- Verify that the snapshot and cache tables reject an unknown `(Region, HouseId)`. Verify that a snapshot or a row in either cache independently prevents house deletion.
- Verify that cleanup keeps houses with retained snapshots or other foreign key references, removes a house once its last snapshot and remaining references are gone, and preserves a house with the same ID in another region. Confirm that retained auction-house index entries and import attempts survive the house removal.
- Verify that the importer creates the house when it saves the first snapshot and reuses the house for subsequent snapshots.
- Prepare a temporary database at `20261212063022_UseSharedBattleNetMedia` with existing auction, import, and catalog data. Start the app and verify that startup applies `AddAuctionStatisticsCaches`, creates both tables, and preserves the existing data. Save a row in each cache, restart, and verify that both rows survive.
