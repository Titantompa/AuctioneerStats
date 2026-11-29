# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Do not include full code blocks here—only schemas, signatures, routes, and config keys.

## 1. Current Status
- **Last Completed Step:** Step 1 (Project Scaffolding & Infrastructure)
- **Solution / Project Name:** `AuctioneerStats`
- **Build & Run Status:** Scaffolded, ready for database migrations on first run

## 2. Configuration (`appsettings.json`)
- `ConnectionStrings:DefaultConnection` – *(Planned: SQLite path)*
- `Storage:DataDirectory` – Dev: `"./data"`, Prod: `"/var/lib/auctionstats"`

## 3. Database Schema (`AppDbContext`)
- **AppDbContext** (`auctionstats_db`): Empty baseline schema (no entities yet)
  - Only `DbContextOptions<AppDbContext>` in constructor
  - Empty `OnModelCreating` override

## 4. Services & Background Workers
- No services registered yet

## 5. UI Pages & Routes (`/Components/Pages`)
- `/` (`Home.razor`, RenderMode: InteractiveServer): Dashboard with hardcoded KPI placeholders (0, 0, None)

## 6. Key Files & Folder Map
- `Program.cs` – Host setup, systemd, ForwardedHeaders, DB init with WAL mode, data directories creation
- `Data/AppDbContext.cs` – EF Core context (empty schema baseline)
- `Data/IDbContextFactory.cs` – Interface definition for future DbContext factory pattern (currently unused)
- `AuctioneerStats.csproj` – Project file with Tailwind build target + EntityFrameworkCore.Sqlite + Microsoft.Extensions.Hosting.Systemd NuGet references
- `appsettings.json` – Production config (DataDirectory: `/var/lib/auctionstats`)
- `appsettings.Development.json` – Development config (DataDirectory: `./data`)
- `Styles/app.css` – Tailwind v4 input with WoW currency color utilities and tabular-nums
- `Components/Layout/MainLayout.razor` – Dark mode shell with navbar, brand title, nav links, status pill
- `Components/Pages/Home.razor` – Dashboard placeholder with 3 KPI cards and upload CTA
- `wwwroot/css/app.css` – Tailwind v4 output (generated on Release publish or manually)

## 7. Known Constraints / Pending Decisions
- [x] Final app name: `AuctioneerStats`
- [x] ASP.NET Core Identity authentication: Skip for MVP (add in later step)
- [x] Step 1 scope: scaffolding + Tailwind shell with empty AppDbContext (no entities yet, KPIs hardcoded to 0)
- [ ] Tailwind CLI binary download instructions documented but not automatic during dev build
