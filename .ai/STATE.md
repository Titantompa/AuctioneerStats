# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Do not include full code blocks here—only schemas, signatures, routes, and config keys. Be specific about which `.ai/STEP*.md` file has been completed!

## 1. Current Status
- **Last Completed Step:** Step 1: Project Scaffolding, Infrastructure & Dark Mode Shell (`.ai/STEP1.md`) ✅
- **Solution / Project Name:** `AuctioneerStats`
- **Build & Run Status:** Build succeeds

## 2. Configuration (`appsettings.json`)
- `ConnectionStrings:DefaultConnection` – SQLite path at production: `/var/lib/auctionstats/auctionstats.db`
- `Storage:DataDirectory` – Production: `/var/lib/auctionstats`, Development: `./data`

## 3. Database Schema (`AppDbContext`)
*No entities yet - empty baseline per Step 1 requirements.*
<!-- Entities to be added in future steps -->

## 4. Services & Background Workers
- `IDbContextFactory<AppDbContext>` -> `AppDbContext` (Transient): SQLite database factory with WAL mode enabled on startup

## 5. UI Pages & Routes (`/Components/Pages`)
- `/` (`Home.razor`, RenderMode: Static): Dashboard with 3 KPI cards (hardcoded placeholders: 0, 0, None) and upload CTA
- `/upload` (placeholder page `PlaceholderPage.razor`, will be replaced in Step 2)

## 6. Key Files & Folder Map
- `Program.cs` – Host setup, systemd, ForwardedHeaders, DB init with migrations
- `Data/AppDbContext.cs` – EF Core context (empty DbSet collection per Step 1)
- `Components/Layout/MainLayout.razor` – Main layout shell with navbar, footer, status pill
- `Components/Pages/Home.razor` – Dashboard page with KPI cards and empty state
- `Components/Pages/PlaceholderPage.razor` – Placeholder for /upload (will be replaced in Step 2)
- `Components/Routes.razor` – Razor component routing definitions
- `wwwroot/css/app.css` – Dark mode CSS with custom properties
- `appsettings.json` – Production configuration
- `appsettings.Development.json` – Development configuration

## 7. Known Constraints / Pending Decisions
- [x] Final app name: `AuctioneerStats`
- [x] ASP.NET Core Identity authentication: Skip for MVP (add in later step)
- [x] Step 1 scope: scaffolding + dark mode shell with **empty** AppDbContext (no entities yet, KPIs hardcoded to 0)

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
- ✅ Created empty `AppDbContext` with zero DbSets (per Step 1 requirements)
- ✅ Initial empty migration created (`InitialEmptyMigration`)
- ✅ WAL mode enabled on startup via `PRAGMA journal_mode=WAL;`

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

### Routing
- ✅ App configured with Blazor routing (`@page "/"`, `@page "/upload"`)
- ✅ Root route redirects to dashboard
- ✅ Upload route set up (will handle page creation in Step 2)
