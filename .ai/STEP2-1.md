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
     - `public string FileHash { get; set; } = "";` (required, unique index, uppercase hex SHA-256)
     - `public string OriginalFileName { get; set; } = "";` (required)
     - `public long FileSizeBytes { get; set; }`
     - `public DateTime ImportedAt { get; set; }` (UTC)
     - `public int RecordsImported { get; set; }`

3. **`Data/Entities/AuctionEntry.cs`** (NEW)
   - Properties:
     - `public long Id { get; set; }` (PK)
     - `public int FactionId { get; set; }` (FK -> `Faction.Id`)
     - `public int ImportedFileId { get; set; }` (FK -> `ImportedFile.Id`)
     - `public int ItemId { get; set; }` (parsed from `item:(\d+)`)
     - `public string ItemName { get; set; } = "";` (required)
     - `public string ItemType { get; set; } = "";` (required: e.g., "Trade Goods", "Consumable", "Weapon")
     - `public string ItemSubType { get; set; } = "";` (required: e.g., "Cloth", "Herb", "Flask")
     - `public int ItemLevel { get; set; }`
     - `public int Quantity { get; set; }` (stack count)
     - `public long Price { get; set; }` (copper value)
     - `public long MinBid { get; set; }` (copper)
     - `public long BuyoutPrice { get; set; }` (copper)
     - `public long FirstSeenTimestamp { get; set; }` (Unix epoch seconds)
     - `public long LastScannedTimestamp { get; set; }` (computed max FirstSeenTimestamp per file)
     - `public string? SellerName { get; set; }`

4. **Update `Data/AppDbContext.cs`**
   - Add `DbSet<Faction> Factions { get; set; }`
   - Add `DbSet<ImportedFile> ImportedFiles { get; set; }`
   - Add `DbSet<AuctionEntry> AuctionEntries { get; set; }`
   - Configure entity relationships via Fluent API (foreign keys)
   - Add indexes:
     - `Factions`: UniqueIndex on `Name`
     - `ImportedFiles`: UniqueIndex on `FileHash`
     - `AuctionEntries`: 
       - Index on `ItemType`
       - Index on `Price`
       - Index on `FirstSeenTimestamp`
       - Index on `LastScannedTimestamp`
       - Index on `Quantity`
       - Composite index on `(FactionId, ItemId, LastScannedTimestamp)`

## Constraints
- Use C# 14 primary constructors (if project supports it)
- All timestamps in UTC for storage, convert to local in UI layer
- SQLite indexes should be configured via Fluent API in `OnModelCreating`
