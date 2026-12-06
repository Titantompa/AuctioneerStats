# Step 3.2 — Add the SQLite Cache Schema

## Goal

Add a durable SQLite cache for item statistics over a UTC timeslot. One row represents one faction, item, and pair of UTC bounds. An hour, seven days, and thirty days use the same entity and key. This milestone covers the schema and startup verification. [Step 3](STEP3.md)

## Deliverables

### Files to Create or Update

1. **`Data/Entities/ItemTimeSlotStatCache.cs`**
   - `Id` (`long` primary key), `FactionId` (`int` foreign key to `Faction.Id`), and `ItemId` (`int`).
   - Store `StartUtc` and `EndUtc` as `DateTime` values. Use the actual bounds supplied or resolved for the request, including any difference in duration caused by a daylight saving transition. [Lookback windows](STEP3-3.md#lookback-windows)
   - For statistics over the whole slot, store the final minimum, P5, P25, and median unit prices as whole copper (`long?`), `SnapshotCount` (`int?`), and `AvgListedUnits` (`double?`). Use the Step 3.1 calculation for any duration. A populated `SnapshotCount` indicates that the whole-slot statistics are available. [UTC slot statistics](STEP3-1.md#utc-slot-statistics)
   - For the screener, the same row can hold the lowest and highest hourly P5 across those bounds as whole copper (`long?`) and the calculated spread percentage (`decimal?`). Calculate the spread from unrounded hourly prices before storing the final values. A populated low and high indicate that the screener result is available. A `null` spread with populated extrema indicates an unavailable percentage. [Screener analytics](STEP3-4.md#item-analytics)
   - Populate each set of fields on demand. For identical bounds, a request for the other statistics fills in the same row. [Cache behavior](STEP3-3.md#cache-behavior)
2. **`Data/AppDbContext.cs`**
   - Expose the entity through a `DbSet` and configure its faction relationship. Create a unique key on faction, item, `StartUtc`, and `EndUtc`.
   - Reuse the existing UTC conversion for both bounds so SQLite reads restore `DateTimeKind.Utc`.
3. **EF Core migration**
   - Generate `AddItemTimeSlotStatCache` and apply it through app startup under the [database replacement policy](CONTEXT.md#database-replacement-policy). Use a temporary database when exercising startup with a pending migration.

Run from the repository root to generate the migration.

```powershell
dotnet ef migrations add AddItemTimeSlotStatCache --project AuctioneerStats/AuctioneerStats.csproj --output-dir Data/Migrations
```

## xUnit Test Cases

- In migrated SQLite with foreign keys enabled, round-trip a row with whole-slot statistics and a row with a screener result. Verify that the populated values survive, including a fractional spread percentage, the unused fields remain null, and both bounds have `DateTimeKind.Utc`. Populate the remaining fields of one row and verify that it holds both results under the same key.
- Verify that SQLite rejects a duplicate composite key and an unknown faction. Verify that a one-hour, seven-day, and thirty-day slot can coexist for one faction and item even when they share an end. Verify that slots can also share a start when their ends differ, and that the same bounds can coexist across factions and items.
- Start the app with a temporary database and verify that the migration is applied. Save a valid row, restart with all migrations applied, and verify that the row survives.
