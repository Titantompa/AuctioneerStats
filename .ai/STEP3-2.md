# Step 3.2 — Add the SQLite Cache Schema

## Goal

Add a durable SQLite table for the UTC hourly statistics produced in [Step 3.1](STEP3-1.md). This milestone covers schema and startup verification. [Step 3](STEP3.md)

## Deliverables

### Files to Create or Update

1. **`Data/ItemHourlyStatCache.cs`**
   - `Id` (`long` primary key), `FactionId` (`int` foreign key to `Faction.Id`), and `ItemId` (`int`).
   - Store the slot's start and end as UTC `DateTime` values. The bounds identify the actual interval, including any difference in duration caused by a daylight saving transition.
   - Store `SnapshotCount` (`int`) and `AvgListedUnits` (`double`). Persist any price amounts as whole copper. Resolve how the cache supplies the inputs for decimal calculations before finalizing the price fields.
2. **`Data/AppDbContext.cs`**
   - Expose the entity through a `DbSet` and configure the faction relationship. Include faction, item, and the UTC interval bounds in the unique key.
   - Reuse the existing UTC conversion so SQLite reads restore `DateTimeKind.Utc`.
3. **EF Core migration**
   - Generate `AddItemHourlyStatCache` and apply it through app startup under the [database replacement policy](CONTEXT.md#database-replacement-policy). Use a temporary database when exercising startup with a pending migration.

Run from the repository root to generate the migration.

```powershell
dotnet ef migrations add AddItemHourlyStatCache --project AuctioneerStats/AuctioneerStats.csproj --output-dir Data/Migrations
```

## xUnit Test Cases

- In migrated SQLite with foreign keys enabled, save and read a cache row. Verify the values and that both interval bounds have `DateTimeKind.Utc`.
- Verify that SQLite rejects a duplicate composite key and an unknown faction. Verify that separate intervals can coexist for one faction and item, and that the same interval can coexist across factions and items.
- Start the app with a temporary database and verify that the migration is applied. Save a valid row, restart with all migrations applied, and verify that the row survives.

## Review Decisions

- Decide what the cache needs to retain so further calculations can use unrounded prices while stored monetary amounts remain whole copper. The screener spread and buy/sell estimates need the same decimal inputs on both a cache hit and a fresh calculation.
