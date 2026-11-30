# Step 1: Project Scaffolding, Infrastructure & Tailwind Dark-Mode Shell

## Goal
Scaffold the .NET 10 Blazor Web App (`AuctioneerStats`), configure SQLite + Linux `systemd` self-hosting infrastructure, set up Tailwind CSS v4 (standalone CLI, no Node.js), and build a clean dark-mode dashboard shell.

## Requirements

### 1. Project & NuGet Packages
- Scaffold a new .NET 10 Blazor Web App (`AuctioneerStats`) with `InteractiveServer` support and no authentication yet.
- Install NuGet packages:
  - `Microsoft.EntityFrameworkCore.Sqlite`
  - `Microsoft.EntityFrameworkCore.Design`
  - `Microsoft.Extensions.Hosting.Systemd`

### 2. Self-Hosting & SQLite Setup (`Program.cs` & `appsettings.json`)
- Call `.UseSystemd()` on the host builder.
- Configure `ForwardedHeadersOptions` (`ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto`).
- Add `Storage:DataDirectory` configuration:
  - `appsettings.Development.json`: `"./data"`
  - `appsettings.json`: `"/var/lib/auctionstats"`
- At startup, ensure `Storage:DataDirectory` and `{DataDirectory}/keys` exist.
- Configure Data Protection (`builder.Services.AddDataProtection().PersistKeysToFileSystem(...)`) to store keys in `{DataDirectory}/keys`.
- Register `IDbContextFactory<AppDbContext>` using SQLite at `{DataDirectory}/auctionstats.db`.
- On startup, create a scope/context, run `await db.Database.MigrateAsync()`, and execute `PRAGMA journal_mode=WAL;`.

### 3. Tailwind CSS v4 Setup (Zero Node.js)
- Remove default Bootstrap files (`wwwroot/lib/bootstrap`, template CSS) and sample pages (`Counter.razor`, `Weather.razor`).
- Set up Tailwind CSS v4 using the standalone CLI binary (`tailwindcss`):
  - Input file: `Styles/app.css` using `@import "tailwindcss";` plus custom utility classes for WoW currency colors (`text-amber-400` for Gold, `text-slate-300` for Silver, `text-orange-400` for Copper) and `tabular-nums`.
  - Output file: `wwwroot/css/app.css`.
  - Include instructions/commands to download the Linux x64 Tailwind v4 standalone binary and optionally hook it into `AuctioneerStats.csproj` on `Release` publish.

### 4. Base UI Shell (`MainLayout.razor` & `Home.razor`)
- **Theme:** Dark mode by default (`bg-slate-950 text-slate-100 antialiased`).
- **Top Navbar (`MainLayout.razor`):**
  - Sticky dark header (`bg-slate-900/90 border-b border-slate-800 backdrop-blur`).
  - Left: **AuctioneerStats** brand title with a warm gold accent (`text-amber-400 font-bold tracking-tight`).
  - Center/Left nav links: **Dashboard** (`/`), **Upload Scan** (`/upload`).
  - Right: Subtle status pill showing `Last Scan: Never` (`bg-slate-800 text-slate-400 text-xs px-2.5 py-1 rounded-full`).
- **Dashboard Placeholder (`Home.razor` at `/`):**
  - Centered container (`max-w-7xl mx-auto px-4 sm:px-6 lg:px-8 py-8`).
  - 3 KPI stat cards in a responsive grid (`bg-slate-900 border border-slate-800 rounded-xl p-5`):
    1. **Tracked Items** (`0`)
    2. **Imported Scans** (`0`)
    3. **Realm / Faction** (`None`)
  - Empty-state card prompting the user to upload their first `Auc-ScanData.lua` file with a primary gold button (`bg-amber-500 hover:bg-amber-400 text-slate-950 font-semibold`) linking to `/upload`.

## Out of Scope (Do NOT Implement Yet)
- **No `Upload.razor` page:** Include the `<a href="/upload">` link in the navbar and button, even though `/upload` will 404 until Step 2.
- **No Database Entities:** `AppDbContext` must contain zero `DbSet` properties (only `DbContextOptions` and an empty `OnModelCreating`). The initial migration should be an empty baseline migration.
- **No Parsing or Statistics Logic:** Do not create any Lua parsers, upload handlers, or statistics services. All KPI numbers on `Home.razor` must be hardcoded placeholders (`0` and `None`).

## Output Instructions
- Provide the exact `dotnet` CLI commands to scaffold the project, add packages, and create the initial EF Core migration.
- Provide complete code for `Program.cs`, `Data/AppDbContext.cs`, `appsettings.json`, `appsettings.Development.json`, `Styles/app.css`, `Components/Layout/MainLayout.razor`, and `Components/Pages/Home.razor`.
- Output the updated `STATE.md` at the end.

