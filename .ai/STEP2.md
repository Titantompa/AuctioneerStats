# Step 2: Database Schema, Lua `ropes` Parser & Scan Upload

## Goal
Implement the SQLite database schema (`Realm`, `Faction`, `ImportedFile`, `AuctionEntry`), build a pure C# parser for WoW 3.3.5a Auctioneer `Auc-ScanData.lua` (`ropes` format), and create the `/upload` Blazor page with SHA-256 duplicate-file detection and bulk import.

## Requirements

### 1. EF Core Entities & Indexes (`Data/`)
Create the following entities and configure them in `AppDbContext.cs` using Fluent API:
- **`Realm`**:
  - `Id` (`int`, PK)
  - `Name` (`string`, required, unique index)
- **`Faction`**:
  - `Id` (`int`, PK)
  - `Name` (`string`, required, unique index — e.g., `"Horde"`, `"Alliance"`, `"Neutral"`)
- **`ImportedFile`**:
  - `Id` (`int`, PK)
  - `FileHash` (`string`, required, unique index — uppercase hex SHA-256 of raw file bytes)
  - `OriginalFileName` (`string`, required)
  - `FileSizeBytes` (`long`)
  - `ImportedAt` (`DateTime` UTC — timestamp when the file was uploaded/imported into the app)
  - `RecordsImported` (`int`)
- **`AuctionEntry`**:
  - `Id` (`long`, PK)
  - `RealmId` (`int`, FK -> `Realm.Id`)
  - `FactionId` (`int`, FK -> `Faction.Id`)
  - `ImportedFileId` (`int`, FK -> `ImportedFile.Id`)
  - `ItemId` (`int` — parsed from `itemLink` `|Hitem:<id>:...`)
  - `ItemName` (`string`, required)
  - `ItemType` (`string`, required — e.g., `"Trade Goods"`, `"Consumable"`, `"Weapon"`)
  - `ItemSubType` (`string`, required — e.g., `"Cloth"`, `"Herb"`, `"Flask"`)
  - `ItemLevel` (`int`)
  - `Quantity` (`int` — stack count)
  - `Price` (`long` — copper value; use `BuyoutPrice` if `> 0`, otherwise `MinBid` / `Price` field)
  - `MinBid` (`long` — copper)
  - `BuyoutPrice` (`long` — copper)
  - `FirstSeenTimestamp` (`long` — Unix epoch seconds from the 8th field of the rope tuple, recording when Auctioneer first spotted the listing)
  - `LastScannedTimestamp` (`long` — Unix epoch seconds representing when the scan snapshot occurred, computed as the maximum `FirstSeenTimestamp` across all entries in the imported file)
  - `SellerName` (`string?`)
  - **Required Indexes on `AuctionEntry`:**
    - `ItemType`
    - `Price`
    - `FirstSeenTimestamp`
    - `LastScannedTimestamp`
    - `Quantity`
    - Composite index on `(RealmId, FactionId, ItemId, LastScannedTimestamp)` for fast time-series analytics queries.

### 2. Auctioneer `Auc-ScanData.lua` Parser (`Services/AuctioneerParser.cs`)
Write a streaming, zero-external-dependency C# parser (do **not** use NLua, MoonSharp, or dynamic Lua execution):
- Navigate `AucScanData` -> `["scans"]` -> `[RealmName]` -> `[FactionName]` -> `["ropes"]`.
- Each element inside `["ropes"]` is a Lua string literal beginning with `"return {"` containing nested Lua array tuples `{ ... },`.
- Unescape Lua string escapes (`\"`, `\\`, `\n`) inside each rope string and parse each tuple into a strongly typed DTO (`ParsedAuctionRecord`), extracting:
  - Index 1: `ItemLink` (extract numeric `ItemId` from `item:(\d+)`)
  - Index 2: `ItemLevel`
  - Index 3: `ItemType`
  - Index 4: `ItemSubType`
  - Index 6: `Price` (base/reference price in copper)
  - Index 8: `FirstSeenTimestamp` (Unix timestamp)
  - Index 9: `ItemName`
  - Index 11: `Quantity` (stack size)
  - Index 14: `MinBid` (copper)
  - Index 16: `BuyoutPrice` (copper)
  - Index 20: `SellerName` (if string/non-nil)
- Handle `nil`, `true`, `false`, numbers, and escaped strings safely without crashing on malformed or trailing commas.

### 3. Import Service (`Services/ScanImportService.cs`)
Register as a scoped/transient service using `IDbContextFactory<AppDbContext>`:
1. Compute the **SHA-256 hash** of the uploaded stream first.
2. Query `ImportedFiles` to check if `FileHash` already exists. If it exists, return an immediate `ImportResult` indicating a duplicate file (include original `ImportedAt` date and filename).
3. Parse the stream using `AuctioneerParser`.
4. Determine `LastScannedTimestamp` as the maximum `FirstSeenTimestamp` across all parsed records in the file (defaulting to `DateTimeOffset.UtcNow.ToUnixTimeSeconds()` if no records have a valid timestamp) and assign it to every `AuctionEntry` in this batch.
5. Upsert `Realm` and `Faction` rows (find existing by `Name` or create new).
6. Insert `ImportedFile` (with `ImportedAt = DateTime.UtcNow`) and bulk-save `AuctionEntry` records in batches (e.g., 2,000 rows per batch with `ChangeTracker.AutoDetectChangesEnabled = false` for fast SQLite throughput) inside a transaction.

### 4. Upload UI (`Components/Pages/Upload.razor` at `/upload`)
- Use `@rendermode InteractiveServer`.
- Allow selecting an `Auc-ScanData.lua` file via Blazor `<InputFile>` (set `maxAllowedSize` to at least `100 * 1024 * 1024` / 100 MB, as SavedVariables files can be large).
- Show clear UI states using the existing Tailwind dark-mode theme (`bg-slate-900`, `border-slate-800`, `amber-400/500`):
  - **Uploading / Parsing / Importing** progress indicator.
  - **Duplicate File Warning** banner (amber/yellow) if the SHA-256 hash already exists in `ImportedFiles`.
  - **Success Summary** card showing Realm(s), Faction(s), scan timestamp (formatted from `LastScannedTimestamp`), total auction entries imported, and elapsed time.
  - **Recent Uploads** table listing the last 10 `ImportedFiles` (Filename, Hash prefix, Imported At, Records Count).

### 5. Wire Up Base UI Shell KPIs (`Home.razor` & `MainLayout.razor`)
Update the placeholder numbers from Step 1 to query real data via `IDbContextFactory<AppDbContext>`:
- **`MainLayout.razor` Top Navbar Pill:**
  - Query the latest scan timestamp (`MAX(LastScannedTimestamp)` from `AuctionEntries`, formatted as `yyyy-MM-dd HH:mm UTC`, or `"Never"` if no scans exist).
- **`Home.razor` KPI Cards:**
  1. **Tracked Items:** Count of distinct `ItemId` values in `AuctionEntries` (`0` if empty).
  2. **Imported Scans:** Total count of rows in `ImportedFiles` (`0` if empty).
  3. **Realm / Faction:** Distinct `Realm` + `Faction` combinations present in `AuctionEntries` (e.g., `"WoW Forever (Horde)"`, `"Multiple"` if more than one, or `"None"` if empty).
- Keep the empty-state upload prompt card visible when `ImportedFiles` is empty, or replace it with a subtle `"Upload Another Scan"` button once at least one scan exists.

## Out of Scope (Do NOT Implement Yet)
- **No Analytics/Charts/Search Pages:** Do not build item search, price history charts, or flip calculators yet.
- **No Entry-Level Deduplication:** Each upload is treated as a complete point-in-time snapshot tied to `ImportedFileId`.

## Output Instructions
- Provide the `dotnet ef migrations add` CLI command for the new schema.
- Provide complete code for all new entities, `AppDbContext.cs`, `AuctioneerParser.cs`, `ScanImportService.cs`, and `Components/Pages/Upload.razor`.
- Update `Program.cs` only to register the new services.
- Output the updated `STATE.md` at the end.

