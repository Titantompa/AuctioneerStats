# Step 2a: Database Schema & Migration Command

## Goal
Create the EF Core entities (`Faction`, `ImportedFile`, `AuctionEntry`) and their Fluent API configuration in `AppDbContext.cs`. Then generate the migration.

## Deliverables
1. **New Entity Files:**
   - `Data/Entities/Faction.cs`
   - `Data/Entities/ImportedFile.cs`
   - `Data/Entities/AuctionEntry.cs`

2. **Update AppDbContext:** Add DbSet properties and Fluent API configuration with indexes to `Data/AppDbContext.cs`

3. **Migration Command:** Provide the CLI command to create and apply migration

## Schema Details

### Faction
- `Id` (int, PK)
- `Name` (string, required, unique index) — values: `"_Alliance"`, `"_Neutral"`, `"_Horde"`

### ImportedFile
- `Id` (int, PK)
- `FileHash` (string, required, unique index) — SHA-256 hex uppercase
- `OriginalFileName` (string, required)
- `FileSizeBytes` (long)
- `ImportedAt` (DateTime UTC)
- `RecordsImported` (int)

### AuctionEntry
- `Id` (long, PK)
- `FactionId` (int, FK -> Faction.Id)
- `ImportedFileId` (int, FK -> ImportedFile.Id)
- `ItemId` (int — extracted from `item:(\d+)` in itemLink)
- `ItemName` (string, required)
- `ItemType` (string, required) — e.g., "Trade Goods", "Consumable"
- `ItemSubType` (string, required) — e.g., "Cloth", "Herb", "Flask"
- `ItemLevel` (int)
- `Quantity` (int)
- `Price` (long — copper value)
- `MinBid` (long — copper)
- `BuyoutPrice` (long — copper)
- `FirstSeenTimestamp` (long — Unix epoch seconds)
- `LastScannedTimestamp` (long — max FirstSeenTimestamp for file)
- `SellerName` (string?)

**Indexes on AuctionEntry:**
- `ItemType`
- `Price`
- `FirstSeenTimestamp`
- `LastScannedTimestamp`
- `Quantity`
- Composite: `(FactionId, ItemId, LastScannedTimestamp)`

## Out of Scope
- No parser or services yet (that's Step 2b/2c)
- No UI page yet (that's Step 2d)

---
🤖 Generated with [Claude Code](https://claude.com/claude-code)
