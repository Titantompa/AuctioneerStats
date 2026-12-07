# Step 3.2 — Add the SQLite Cache Schema

## Goal

Add separate durable SQLite caches for whole-slot item statistics and screener summaries. Each table uses one row per faction, item, and exact pair of UTC bounds, regardless of duration. This milestone covers the schema and startup verification. [Step 3](STEP3.md)

## Deliverables

### Files to Create or Update

1. **`Data/Entities/ItemTimeSlotStatCache.cs`**
   - `Id` (`long` primary key), `FactionId` (`int` foreign key to `Faction.Id`), and `ItemId` (`int`).
   - Store `StartUtc` and `EndUtc` as `DateTime` values. Use the actual bounds supplied or resolved for the request, including any difference in duration caused by a daylight saving transition. [Lookback windows](STEP3-3.md#lookback-windows)
   - Store the final minimum, P5, P25, and median unit prices as whole copper (`long`), `SnapshotCount` (`int`), and `AvgListedUnits` (`double`). Use the Step 3.1 calculation for any duration. [UTC slot statistics](STEP3-1.md#utc-slot-statistics)
2. **`Data/Entities/ScreenerSlotStatCache.cs`**
   - Use the same types for `Id`, `FactionId`, `ItemId`, `StartUtc`, and `EndUtc`. Store the actual resolved UTC lookback bounds.
   - Store the lowest and highest hourly P5 as whole copper (`long`) and the calculated spread percentage (`decimal?`). Calculate the spread from unrounded hourly prices before storing the final values. A `null` spread means the percentage is unavailable. [Screener analytics](STEP3-4.md#item-analytics)
3. **`Data/AppDbContext.cs`**
   - Expose each entity through its own `DbSet`. Configure the faction foreign key and a unique index on `(FactionId, ItemId, StartUtc, EndUtc)` for each table.
   - Reuse the existing UTC conversion for both bounds on each entity so SQLite reads restore `DateTimeKind.Utc`.
4. **EF Core migration**
   - `AddItemTimeSlotStatCache` is the original cache migration. Generate `SplitScreenerSlotStatCache` to create the screener table and give the whole-slot table its final shape. Apply it through app startup under the [database replacement policy](CONTEXT.md#database-replacement-policy). Use a temporary database when exercising startup with a pending migration.

Run from the repository root to generate the migration.

```powershell
dotnet ef migrations add SplitScreenerSlotStatCache --project AuctioneerStats/AuctioneerStats.csproj --output-dir Data/Migrations
```

## xUnit Test Cases

- In migrated SQLite with foreign keys enabled, round-trip both entities with identical keys. Verify that both bounds have `DateTimeKind.Utc`, that the exact supplied timestamps survive a clock change, and that the screener spread preserves fractional values and can be null.
- Verify that each table rejects a duplicate composite key and an unknown faction. Verify that one-hour, seven-day, and thirty-day slots can share an end, that slots with different ends can share a start, and that the same bounds can coexist across factions and items.
- Start the app with a temporary database on the original cache migration and verify that startup applies the split. Save a row in each table, restart with all migrations applied, and verify that both survive.
