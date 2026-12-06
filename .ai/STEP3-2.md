# Step 3.2 — Add the SQLite Cache Schema

## Goal

Add a durable SQLite table for the UTC hourly statistics produced in [Step 3.1](STEP3-1.md). This milestone covers schema and startup verification. [Step 3](STEP3.md)

## Deliverables

### Files to Create or Update

1. **`Data/ItemHourlyStatCache.cs`**
   - `Id` (`long` primary key), `FactionId` (`int` foreign key to `Faction.Id`), and `ItemId` (`int`).
   - `LookbackDays` (`int`, `7`, `30`, or `0` for all time), `DayOfWeekUtc` (`int`, Sunday `0` through Saturday `6`), and `HourUtc` (`int`, `0` through `23`).
   - `SnapshotCount` (`int`), `MinUnitPrice`, `P5UnitPrice`, `P25UnitPrice`, and `MedianUnitPrice` (all `long`, in copper), and `AvgListedUnits` (`double`).
   - `CacheVersionTimestamp` (`DateTime`, UTC), set to the maximum per-auction `ScannedTimestamp` for the cache row's `(FactionId, ItemId)` visible when the grid was materialized.
2. **`Data/AppDbContext.cs`**
   - Expose the entity through a `DbSet` and configure the faction relationship and the unique composite index on `(FactionId, ItemId, LookbackDays, DayOfWeekUtc, HourUtc)`.
   - Reuse the existing UTC conversion so SQLite reads restore `DateTimeKind.Utc`.
3. **EF Core migration**
   - Generate `AddItemHourlyStatCache` and apply it through app startup under the [database replacement policy](CONTEXT.md#database-replacement-policy). Use a temporary database when exercising startup with a pending migration.

Run from the repository root to generate the migration.

```powershell
dotnet ef migrations add AddItemHourlyStatCache --project AuctioneerStats/AuctioneerStats.csproj --output-dir Data/Migrations
```

## xUnit Test Cases

- In migrated SQLite with foreign keys enabled, save and read a cache row. Verify the values and `CacheVersionTimestamp.Kind == DateTimeKind.Utc`.
- Verify that SQLite rejects a duplicate composite key and an unknown faction. Verify that the same item and slot can coexist for different factions and lookbacks.
- Start the app with a temporary database and verify that the migration is applied. Save a valid row, restart with all migrations applied, and verify that the row survives.
