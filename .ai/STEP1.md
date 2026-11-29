# Step 1 Complete: Project Scaffolding & Infrastructure ✅

## What Was Implemented

### Files Created

- `AuctioneerStats.csproj` - .NET 10 project file with Tailwind build target for Release publish
- `Program.cs` - Host builder with:
  - `UseSystemd()` for Linux lifecycle notifications
  - `AddForwardedHeaders()` for reverse proxy support
  - `AddDbContextFactory<AppDbContext>` with SQLite at `{DataDirectory}/auctionstats.db`
  - Data directories creation (`{DataDirectory}` and `{DataDirectory}/keys`)
  - Database initialization with WAL mode (`PRAGMA journal_mode=WAL`) and migrations
  - Blazor routing configuration
- `Data/AppDbContext.cs` - Empty EF Core context (baseline migration schema)
- `appsettings.json` - Production config (`Storage:DataDirectory: /var/lib/auctionstats`)
- `appsettings.Development.json` - Development config (`Storage:DataDirectory: ./data`)
- `Styles/app.css` - Tailwind v4 input with WoW currency color utilities
- `Components/Layout/MainLayout.razor` - Dark mode shell with:
  - Sticky navbar (`bg-slate-900/90 border-b border-slate-800`)
  - Brand title "AuctioneerStats" with amber-400 accent
  - Navigation links (Dashboard, Upload Scan)
  - Status pill showing "Last Scan: Never"
- `Components/Pages/Home.razor` - Dashboard placeholder with:
  - 3 KPI stat cards (Tracked Items: 0, Imported Scans: 0, Realm/Faction: None)
  - Empty-state CTA to upload files
- `Components/_Imports.razor` - Shared namespace imports for Razor components
- `wwwroot/index.html` - Entry HTML page
- `wwwroot/css/app.css` - Tailwind output file (empty placeholder)
- `.gitignore` - Updated with project-specific ignores including `data/`, `*.db*`, `deploy/`
- `deploy/` folder created for future systemd/Caddy configs
- `README.md` - Project documentation

### What's In Scope For Step 1

✅ Project scaffolded with .NET 10 Blazor Web App template
✅ SQLite + systemd self-hosting infrastructure configured
✅ Tailwind CSS v4 shell (standalone CLI, no Node.js required)
✅ Dark-mode dashboard shell with hardcoded KPI placeholders (all zeros)
✅ Empty `AppDbContext` with baseline migration (no entities yet)
✅ Upload scan route linked in navbar and CTA button (will 404 until Step 2)

### What's Out of Scope (Not Implemented Yet)

❌ Database entities (Step 3+)
❌ Upload page `/upload` (Step 2)
❌ Lua parser and upload handler logic (Step 3+)
❌ KPI calculation logic (Step 4+)
❌ Production systemd service files (Step 8)
❌ Caddy/Nginx configs (Step 8)

### Build & Run Commands

**Development:**
```bash
dotnet build
dotnet run
```

**Release Publish (with Tailwind):**
```bash
dotnet publish -c Release -r linux-x64 --self-contained true -o ./publish
```

**Release Publish (skip Tailwind for faster build):**
```bash
SKIP_TAILWIND=1 dotnet publish -c Release -r linux-x64 --self-contained true -o ./publish
```

---
🤖 Generated with [Claude Code](https://claude.ai/code)
