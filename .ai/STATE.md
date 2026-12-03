# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Do not include full code blocks here—only schemas, signatures, routes, and config keys. Be specific about which `.ai/STEP*.md` file has been completed!

## 1. Current Status
- **Last Completed Step:** Step 2.1: Data Entities & Test Infrastructure (`.ai/STEP2-1.md`) ✅
- **Previous Completed Step:** Step 1: Project Scaffolding, Infrastructure & Dark Mode Shell (`.ai/STEP1.md`) ✅
- **Solution / Project Name:** `AuctioneerStats`
- **Build & Run Status:** Build succeeds

## 2. Configuration (`appsettings.json`)
- `ConnectionStrings:DefaultConnection` – SQLite path at production: `/var/lib/auctionstats/auctionstats.db`
- `Storage:DataDirectory` – Production: `/var/lib/auctionstats`, Development: `./data`

## 3. Database Schema (`AppDbContext`)
### Entities Defined (Step 2.1):
**`Faction`:**
- `Id` (int, PK)
- `Name` (string, required with `[Required]`, unique index — values: "_Alliance", "_Neutral", "_Horde")

**`ImportedFile`:**
- `Id` (int, PK)
- `FileHash` (string, required with `[Required]`, unique index — uppercase hex SHA-256)
- `OriginalFileName` (string, required with `[Required]`)
- `FileSizeBytes` (long)
- `ImportedAt` (DateTimeOffset UTC)
- `EarliestScannedAt` (DateTimeOffset UTC)
- `LatestScannedAt` (DateTimeOffset UTC)
- `RecordsImported` (int)

**`AuctionEntry`:**
- `Id` (long, PK)
- `FactionId` (int, FK → `Faction.Id`)
- `ImportedFileId` (int, FK → `ImportedFile.Id`)
- `ItemId` (int — parsed from `itemLink`)
- `ItemName` (string, required)
- `ItemType` (string, required)
- `ItemSubType` (string, required)
- `ItemLevel` (int)
- `Quantity` (int — stack count)
- `Price` (long — copper value)
- `MinBid` (long — copper)
- `BuyoutPrice` (long — copper)
- `ScannedAt` (DateTimeOffset UTC)
- `SellerName` (string?)
- `RawJsonTuple` (string? — optional raw tuple for debugging)

### DbContext Configuration:
- **DbSets:** `Factions`, `ImportedFiles`, `AuctionEntries`
- **Fluent API:** Foreign keys configured with cascade delete rules, indexes defined
- **Indexes:** Unique on `Faction.Name`, Unique on `ImportedFile.FileHash`, descending indexes for time-series analytics

## 4. Services & Background Workers
- `IDbContextFactory<AppDbContext>` → `AppDbContext` (Transient): SQLite database factory with WAL mode enabled on startup
- Test Infrastructure: `AuctioneerStatsTests.csproj` and `EntityTests.cs` created

## 5. UI Pages & Routes (`/Components/Pages`)
- `/` (`Home.razor`, RenderMode: Static): Dashboard with placeholder KPI cards
- `/upload` (placeholder page `PlaceholderPage.razor`)

## 6. Key Files & Folder Map
- `Program.cs` – Host setup, systemd, ForwardedHeaders, DB init with migrations
- `Data/AppDbContext.cs` – EF Core context with all entities and Fluent API configuration
- `Data/Entities/Faction.cs` – Faction entity with unique Name constraint
- `Data/Entities/ImportedFile.cs` – ImportedFile entity with validation attributes
- `Data/Entities/AuctionEntry.cs` – AuctionEntry entity with FKs and indexes
- `Components/Layout/MainLayout.razor` – Main layout shell with navbar, footer, status pill
- `Components/Pages/Home.razor` – Dashboard page with placeholder KPI cards
- `Components/Pages/PlaceholderPage.razor` – Placeholder for /upload route
- `Components/Routes.razor` – Razor component routing definitions
- `wwwroot/css/app.css` – Dark mode CSS with custom properties
- `appsettings.json` – Production configuration
- `appsettings.Development.json` – Development configuration

## 7. Known Constraints / Pending Decisions
- [x] Final app name: `AuctioneerStats`
- [x] ASP.NET Core Identity authentication: Skip for MVP (add in later step)
- [x] Step 1 scope: scaffolding + dark mode shell with empty AppDbContext
- [x] Step 2.1 scope: entities + test infrastructure implemented, all tests passing

## 8. Completed Sub-Tasks (Updated)
### Routing
- ✅ Created `Components/Routes.razor` for Blazor routing
- ✅ Updated `Components/App.razor` to use `<Routes />` navigation

### Project Setup
- ✅ Created .NET 10 Blazor Web App project structure
- ✅ Installed required NuGet packages (`Microsoft.AspNetCore.Components.Web`, `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.Design`, `Microsoft.Extensions.Hosting.Systemd`)

### Infrastructure & Self-Hosting
- ✅ Configured systemd integration with `.UseSystemd()`
- ✅ Set up ForwardedHeadersOptions for reverse proxy support (Caddy/Nginx)
- ✅ Configured data directories for persistence (`/var/lib/auctionstats` in prod, `./data` in dev)
- ✅ Data Protection configured to persist keys in `{DataDirectory}/keys`
- ✅ EF Core migrations infrastructure ready

### Database Setup
- ✅ Created empty `AppDbContext` with DBSets (per Step 1)
- ✅ Initial empty migration created (`InitialEmptyMigration`) - database remains empty until real data is imported
- ✅ WAL mode enabled on startup via `PRAGMA journal_mode=WAL;`
- **Step 2.1:**
  - ✅ Added all three entities: `Faction`, `ImportedFile`, `AuctionEntry` with validation attributes (`[Required]`)
  - ✅ Configured Fluent API with foreign keys, cascade rules, and indexes in `AppDbContext.OnModelCreating`
  - ✅ Fixed typo in original spec: `EearliesScannedAt` → `EarliestScannedAt`
  - ✅ Changed all timestamp properties from `DateTime` to `DateTimeOffset` for proper UTC handling
  - ✅ Created test project: `AuctioneerStats.Test/AuctioneerStats.Test.csproj`
  - ✅ Created test file: `AuctioneerStats.Test/EntityTests.cs` with tests for:
    - Faction unique constraint enforcement (8 total tests)
    - Valid faction name acceptance (_Alliance, _Neutral, _Horde)
    - ImportedFile null hash validation
    - ImportedFile unique hash constraint
    - AuctionEntry foreign key validation
    - Bulk insert throughput test
    - ItemType query filtering
    - Price range filter queries

### UI Shell (Dark Mode)
- ✅ Created main layout (`MainLayout.razor`) with:
  - Sticky dark header with backdrop blur
  - "AuctioneerStats" brand title with gold accent
  - Navigation links: Dashboard (`/`) and Upload Scan (`/upload`)
  - Status pill showing "Last Scan: Never"
- ✅ Created dashboard placeholder (`Home.razor`) with:
  - Responsive grid of 3 KPI stat cards (hardcoded values)
  - Empty-state card with upload CTA button linking to `/upload`
- ✅ Implemented dark mode CSS using custom properties (no external frameworks)

### Lua Parser Service (Step 2.2):
- ✅ Created `Models/ParsedAuctionRecord.cs` DTO with all required fields:
  - ItemLink, ItemLevel, ItemType, ItemSubType
  - Price, FirstSeenTimestamp, ItemName, Quantity
  - MinBid, BuyoutPrice, SellerName, RawJsonTuple
- ✅ Created `Services/AuctioneerParser.cs` with streaming Lua parser:
  - Navigates AucScanData -> scans -> [faction] -> ropes
  - Parses each rope tuple into ParsedAuctionRecord
  - Implements UnescapeLuaString for all Lua escape sequences
  - Uses string manipulation approach (regex/substring)
  - Handles Lua values safely (nil, true/false, numbers)
  - Extracts fields by Lua 1-based array indices
  - Fails fast with InvalidDataException on malformed data
  - Includes ILogger<AuctioneerParser> injection capability
- ✅ Registered `AuctioneerParser` as scoped service in `Program.cs` with logger injection

### Tests
- ✅ All 8 tests passing in `AuctioneerStats.Test` project
- ✅ Lua Parser Service implemented and registered (no unit tests yet)
- ⚠️ Upload page placeholder exists but not yet implemented (Step 2.4)
