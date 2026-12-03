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
- `Name` (string, required, unique index — values: "_Alliance", "_Neutral", "_Horde")

**`ImportedFile`:**
- `Id` (int, PK)
- `FileHash` (string, required, unique index — uppercase hex SHA-256)
- `OriginalFileName` (string, required)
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
- `ItemType` (string, required: e.g., "Trade Goods", "Consumable")
- `ItemSubType` (string, required: e.g., "Cloth", "Herb")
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
- **Fluent API:** Foreign keys configured, indexes defined on `ItemType`, `Price`, `ScannedAt`, `Quantity`, composite `(FactionId, ItemId, ScannedAt)`
- **Indexes:** Unique on `Faction.Name`, Unique on `ImportedFile.FileHash`, descending indexes for time-series analytics

## 4. Services & Background Workers
- `IDbContextFactory<AppDbContext>` → `AppDbContext` (Transient): SQLite database factory with WAL mode enabled on startup
- Test Infrastructure: `AuctioneerStatsTests.csproj` and `EntityTests.cs` created

## 5. UI Pages & Routes (`/Components/Pages`)
- `/` (`Home.razor`, RenderMode: Static): Dashboard with placeholder KPI cards (will be wired in Step 2.2)
- `/upload` (placeholder page `PlaceholderPage.razor`, will be replaced in Step 2.2)

## 6. Key Files & Folder Map
- `Program.cs` – Host setup, systemd, ForwardedHeaders, DB init with migrations
- `Data/AppDbContext.cs` – EF Core context with all entities and Fluent API configuration (Step 2.1)
- `Data/Entities/Faction.cs` – Faction entity with unique Name constraint
- `Data/Entities/ImportedFile.cs` – ImportedFile entity with UTC timestamps
- `Data/Entities/AuctionEntry.cs` – AuctionEntry entity with FKs and indexes
- `Components/Layout/MainLayout.razor` – Main layout shell with navbar, footer, status pill
- `Components/Pages/Home.razor` – Dashboard page with placeholder KPI cards
- `Components/Pages/PlaceholderPage.razor` – Placeholder for /upload (will be replaced in Step 2)
- `Components/Routes.razor` – Razor component routing definitions
- `wwwroot/css/app.css` – Dark mode CSS with custom properties
- `appsettings.json` – Production configuration
- `appsettings.Development.json` – Development configuration

## 7. Known Constraints / Pending Decisions
- [x] Final app name: `AuctioneerStats`
- [x] ASP.NET Core Identity authentication: Skip for MVP (add in later step)
- [x] Step 1 scope: scaffolding + dark mode shell with empty AppDbContext (no entities yet, KPIs hardcoded to 0)
- [x] Step 2.1 scope: entities + test infrastructure implemented as project progresses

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
- ✅ Created empty `AppDbContext` with zero DbSets (per Step 1)
- ✅ Initial empty migration created (`InitialEmptyMigration`)
- ✅ WAL mode enabled on startup via `PRAGMA journal_mode=WAL;`
- **Step 2.1:**
  - ✅ Added all three entities: `Faction`, `ImportedFile`, `AuctionEntry`
  - ✅ Configured Fluent API with foreign keys and indexes in `AppDbContext.OnModelCreating`
  - ✅ Fixed typo in `ImportedFile`: `EearliesScannedAt` → `EarliestScannedAt`
  - ✅ Changed all timestamp properties from `DateTime` to `DateTimeOffset` for proper UTC handling
  - ✅ Created test project: `Data/AuctioneerStatsTests.csproj`
  - ✅ Created test file: `Data/AuctioneerStats.Tests/EntityTests.cs` with tests for:
    - Faction unique constraint enforcement
    - Valid faction name acceptance
    - ImportedFile null hash validation
    - ImportedFile unique hash constraint
    - AuctionEntry foreign key validation
    - Bulk insert throughput (<5s for 2000+ records)
    - ItemType query filtering
    - Price range filter queries

### UI Shell (Dark Mode)
- ✅ Created main layout (`MainLayout.razor`) with:
  - Sticky dark header with backdrop blur
  - "AuctioneerStats" brand title with gold accent
  - Navigation links: Dashboard (`/`) and Upload Scan (`/upload`)
  - Status pill showing "Last Scan: Never"
- ✅ Created dashboard placeholder (`Home.razor`) with:
  - Responsive grid of 3 KPI stat cards (hardcoded values, to be wired in Step 2.2)
  - Empty-state card with upload CTA button linking to `/upload`
- ✅ Implemented dark mode CSS using custom properties (no external frameworks)
