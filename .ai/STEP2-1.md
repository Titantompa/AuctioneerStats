# Step 2.1: Define Data Entities

## Goal
Create EF Core entities for `Faction`, `ImportedFile`, and `AuctionEntry`, then update `AppDbContext` with DBSets and Fluent API configurations including required indexes.

## Deliverables

### Files to Create/Update

1. **`Data/Entities/Faction.cs`** (NEW)
   - Properties:
     - `public int Id { get; set; }` (PK)
     - `public string Name { get; set; } = "";` (required, unique index)
     - Allowed values: `"_Alliance"`, `"_Neutral"`, `"_Horde"`
   
2. **`Data/Entities/ImportedFile.cs`** (NEW)
   - Properties:
     - `public int Id { get; set; }` (PK)
     - `public string? FileHash { get; set; }` (uppercase hex SHA-256 of the bytes received, including partial uploads, or null when the attempt fails before any bytes are read)
     - `public string? FileVersion { get; set; }` (validated version from `AucScanData["Version"]` when available)
     - `public string OriginalFileName { get; set; } = "";` (required)
     - `public long FileSizeBytes { get; set; }` (number of bytes received)
     - `public DateTime ImportedAt { get; set; }` (UTC)
     - `public DateTime? EarliestScannedAt { get; set; }` (earliest `AuctionEntry.LastScannedTimestamp` in UTC, null when there are no entries)
     - `public DateTime? LatestScannedAt { get; set; }` (latest `AuctionEntry.LastScannedTimestamp` in UTC, null when there are no entries)
     - `public int RecordsImported { get; set; }`
     - `public bool Succeeded { get; set; }` (true for a completed import, including one with zero entries)
   - Store failed attempts with `Succeeded = false` and `RecordsImported = 0`. Each retry gets its own row.

3. **`Data/Entities/AuctionEntry.cs`** (NEW)
   - Properties:
     - `public long Id { get; set; }` (PK)
     - `public int FactionId { get; set; }` (FK -> `Faction.Id`)
     - `public int ImportedFileId { get; set; }` (FK -> `ImportedFile.Id`)
     - `public int ItemId { get; set; }` (parsed from `item:(\d+)`)
     - `public string ItemName { get; set; } = "";` (required)
     - `public int ItemType { get; set; }` (WoW class ID from the Forever parser)
     - `public int ItemSubType { get; set; }` (WoW subclass ID within the class; resolve labels in the UI when a translation table is available)
     - `public int ItemLevel { get; set; }`
     - `public int Quantity { get; set; }` (stack count)
     - `public long Price { get; set; }` (copper value)
     - `public long MinBid { get; set; }` (copper)
     - `public long BuyoutPrice { get; set; }` (copper)
     - `public DateTime ScannedTimestamp { get; set; }` (UTC)
     - `public DateTime LastScannedTimestamp { get; set; }` (UTC, computed max ScannedTimestamp per file)
     - `public string? SellerName { get; set; }`

4. **Update `Data/AppDbContext.cs`**
   - Add `DbSet<Faction> Factions { get; set; }`
   - Add `DbSet<ImportedFile> ImportedFiles { get; set; }`
   - Add `DbSet<AuctionEntry> AuctionEntries { get; set; }`
   - Configure entity relationships via Fluent API (foreign keys)
   - Persist `Succeeded` as a non-nullable SQLite boolean. Require a valid hash for successful imports and validate the format of every stored hash.
   - Add indexes:
     - `Factions`: UniqueIndex on `Name`
     - `ImportedFiles`: Unique index on `FileHash` for rows where `Succeeded` is true
     - `AuctionEntries`: 
       - Index on `ItemType`
       - Index on `Price`
       - Index on `ScannedTimestamp`
       - Index on `LastScannedTimestamp`
       - Index on `Quantity`
       - Composite index on `(FactionId, ItemId, LastScannedTimestamp)`

## Constraints
- Use C# 14 primary constructors (if project supports it)
- Keep all timestamps in UTC. Restore UTC `DateTime.Kind` when reading from SQLite and convert to the user's timezone in the UI.
- SQLite indexes should be configured via Fluent API in `OnModelCreating`
- Include an EF Core migration for the schema. See the database replacement policy in [CONTEXT.md](CONTEXT.md).

## xUnit Test Cases (Add after entities are implemented)

Add `AutoTest/EntityTests.cs` to the existing test project with these repeatable SQLite tests:

### 1. Faction Entity Tests
- **Faction_UniqueId_GeneratesAuto**: Create two Faction entities with same Name="_Alliance", insert, verify only one exists in DB (unique constraint enforced)
- **Faction_ValidNamesAccepted**: Test insertion of all three valid faction names: `"_Alliance"`, `"_Neutral"`, `"_Horde"`

### 2. ImportedFile Entity Tests
- Verify that two successful imports with the same hash violate the unique index.
- Verify that repeated failed attempts and a later successful import can share a hash.
- Verify that a successful import requires a hash, a failed attempt can omit the hash, and a malformed hash is rejected for both outcomes.

### 3. AuctionEntry Entity Tests
- **AuctionEntry_FkValidation**: Create AuctionEntry with invalid FactionId or ImportedFileId that don't exist, verify database constraint catches it
- **AuctionEntry_BulkInsertThroughput**: Insert 2000+ AuctionEntries with `AutoDetectChangesEnabled = false`, measure insertion time (should be <5 seconds)

### 4. Query & Index Tests
- **AuctionQuery_ItemsByItemType**: Query `DbSet<AuctionEntries>` filtered by `ItemType == 7` (Tradeskill), verify result count matches expected
- **AuctionQuery_PriceRangeFilter**: Query entries where `Price > 100000` (copper), verify correct results

### 5. Integration Test Setup
- Add `AutoTest/Utils/TestDbContextFactory.cs` to create an in-memory SQLite database and apply the migrations for each test.
- Use `[CollectionDefinition("DatabaseTests")]` to share the factory across test classes in the collection. Mark test classes with `[Collection("DatabaseTests")]`.
