# Step 1: Project Scaffolding, Infrastructure & Dark Mode Shell

## Goal
Scaffold the .NET 10 Blazor Web App (`AuctioneerStats`), configure SQLite + Linux `systemd` self-hosting infrastructure, and build a clean dark-mode dashboard shell.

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
- On startup, apply migrations under the [database replacement policy](CONTEXT.md#database-replacement-policy) and enable WAL mode with `PRAGMA journal_mode=WAL;`.

### 3. Base UI Shell (`MainLayout.razor` & `Home.razor`)
- **Theme:** Dark mode by default using inline CSS classes for styling (no external CSS framework).
- **Top Navbar (`MainLayout.razor`):**
  - Sticky dark header with backdrop blur effect.
  - Left: **AuctioneerStats** brand title with a warm gold accent.
  - Center/Left nav links: **Dashboard** (`/`), **Upload Scan** (`/upload`).
  - Right: Subtle status pill showing `Last Scan: Never`.
- **Dashboard Placeholder (`Home.razor` at `/`):**
  - Centered container with responsive layout.
  - 3 KPI stat cards in a responsive grid:
    1. **Tracked Items** (`0`)
    2. **Imported Scans** (`0`)
    3. **Faction** (`None`)
  - Empty-state card prompting the user to upload their first `Auc-ScanData.lua` file with a primary button linking to `/upload`.

## Out of Scope (Do NOT Implement Yet)
- **No `Upload.razor` page:** Include the navigation link and button, even though `/upload` will 404 until Step 2.
- **No Database Entities:** `AppDbContext` must contain zero `DbSet` properties (only `DbContextOptions` and an empty `OnModelCreating`). The initial migration should be an empty baseline migration.
- **No Parsing or Statistics Logic:** Do not create any Lua parsers, upload handlers, or statistics services. All KPI numbers on `Home.razor` must be hardcoded placeholders (`0` and `None`).

## Output Instructions
- Provide the exact `dotnet` CLI commands to scaffold the project, add packages, and create the initial EF Core migration.
- Provide complete code for `Program.cs`, `Data/AppDbContext.cs`, `appsettings.json`, `appsettings.Development.json`, `Components/Layout/MainLayout.razor`, and `Components/Pages/Home.razor`.
- Output the updated `STATE.md` at the end.
