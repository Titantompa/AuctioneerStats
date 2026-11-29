# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

`AuctioneerStats` is a self-hosted ASP.NET Core Blazor Web App that extracts and displays statistics from Auctioneer save files (`Auc-ScanData.lua`). It runs as a systemd service on bare-metal Linux servers.

## Tech Stack

- **Framework:** ASP.NET Core 10
- **UI:** Blazor Web App with Static SSR (default) + `@rendermode InteractiveServer` for interactivity
- **Database:** SQLite via EF Core 10
- **Styling:** Tailwind CSS v4 (standalone CLI, no Node.js required)
- **Deployment:** Linux systemd service with Caddy/Nginx reverse proxy

## Project Structure

```
AuctioneerStats/
├── .ai/                    # Agent step files for sequential development
│   ├── STATE.md           # Current implementation state summary
│   ├── CONTEXT.md         # Architecture rules and coding conventions
│   └── STEP*.md           # Step-by-step implementation specs (STEP1-8)
├── Components/            # Blazor components
│   ├── Layout/           # MainLayout, NavMenu
│   ├── Pages/            # Routable pages (Home, Upload, etc.)
│   └── Shared/           # Reusable UI components
├── Data/                 # EF Core context and migrations
├── Services/             # Business logic and background workers
├── wwwroot/              # Static assets
└── Styles/               # Tailwind source CSS
```

## Development Workflow

### Sequential Step Implementation

The project is built incrementally through steps defined in `.ai/STEP*.md`:

1. **Read the current state:** Always read `.ai/STATE.md` first to understand what's implemented
2. **Read the next step:** Read `.ai/STEP[N].md` where N is the first uncompleted step
3. **Implement the step:** Follow requirements in `.ai/STEP[N].md`, creating/updating files as needed
4. **Update STATE.md:** At step completion, update `.ai/STATE.md` with actual implementation state (not placeholders)

**Important:** Steps must be completed sequentially. Do not implement Step N+1 features until Step N is complete and reflected in `STATE.md`.

### Key Directories & Files by Phase

| Phase | Files to Create/Update |
|-------|------------------------|
| Scaffolding (Step 1) | `Program.cs`, `Data/AppDbContext.cs`, `appsettings.json`, `Styles/app.css`, `Components/Layout/MainLayout.razor`, `Components/Pages/Home.razor` |
| Services (Steps 2-3) | `Services/*`, `Data/Entities/*`, additional DbContext DbSets |
| Pages (Step 4) | `Components/Pages/*` for routes like `/upload`, `/dashboard` |
| Production (Steps 6-8) | `deploy/` folder with systemd, Caddy/Nginx configs, health checks |

### Common Commands

**Build & Run:**
```bash
# Development
dotnet build
dotnet run

# Release publish (includes Tailwind compile if SKIP_TAILWIND not set)
dotnet publish -c Release -r linux-x64 --self-contained true -o ./publish
```

**Tailwind CSS Build:**
```bash
# Manual build (during development)
tailwindcss -i Styles/app.css -o wwwroot/css/app.css

# Automatic during Release publish (handled in AuctioneerStats.csproj)
SKIP_TAILWIND=1 dotnet publish -c Release ...  # Skip Tailwind if needed
```

**Database Migrations:**
Migrations are applied automatically on startup via `Database.MigrateAsync()`. For manual migration:
```bash
dotnet ef migrations add <Name> --project Data --startup AuctioneerStats.csproj
dotnet ef database update
```

## Architecture Rules

### Self-Hosting & Linux Deployment

- **Systemd Integration:** Use `.UseSystemd()` on host builder for lifecycle notifications
- **Reverse Proxy Headers:** Always configure `ForwardedHeadersOptions` (XForwardedFor, XForwardedProto)
- **Data Directories:** Configurable paths (`./data` in dev, `/var/lib/<appname>` in prod)
- **SQLite Concurrency:** Enable WAL mode (`PRAGMA journal_mode=WAL;`) on startup
- **Zero Cloud Dependencies:** No Azure/AWS; use local file storage, SQLite, IMemoryCache
- **Data Protection:** Store keys in `{DataDirectory}/keys` via `PersistKeysToFileSystem`

### Timezone Handling

- **Storage:** All timestamps in UTC (`DateTime.UtcNow`, `DateTimeOffset.UtcNow`)
- **Presentation:** Convert to user's browser timezone only in Blazor UI layer

### Component Design

- Keep `@code` blocks concise; extract business logic into injected services
- Inject `IDbContextFactory<AppDbContext>` inside Interactive Blazor components (avoid scoped DbContext)
- Use `.razor.css` for component-scoped styles when needed

### Styling Convention

- Dark mode first (`bg-slate-950` canvas, `bg-slate-900` cards, `border-slate-800`)
- Primary accent: `amber-400/500`
- Currency colors: Gold (`text-amber-400`), Silver (`text-slate-300`), Copper (`text-orange-400`)
- Use `tabular-nums` on all numeric data

## Important Notes

- **Current State:** Project is in early scaffolding phase (Step 1 complete). Code does not yet exist in repository.
- **No Tests Yet:** Unit tests will be added in later steps.
- **Authentication:** ASP.NET Core Identity planned but skipped for MVP.
- **.NET 10 Features:** Uses C# 14 primary constructors, top-level statements in `Program.cs`.

## State Tracking Documentation

**Always read `.ai/STATE.md` before and after changes:** This file tracks the actual implementation state (entities, services, routes currently defined). Update it at the end of each step to reflect what's implemented—do not leave placeholders. See `CONTEXT.md` section 4 for formatting guidelines.

## Agent Instructions

### Before Making Changes

1. Read `.ai/STATE.md` to understand current implementation state
2. Determine which step you're implementing (find first incomplete step in `.ai/STEP*.md`)
3. Read the relevant step spec before writing code
4. Only create files that don't exist; update existing files using Edit()

### During Implementation

- **Token Efficiency:** Output complete code only for new files or specific sections being modified
- **State Tracking:** Update `STATE.md` at end of each step with CURRENT implementation state (entities, services, routes actually defined)
- **No Reuse:** Don't repeat content from STEP*.md in STATE.md — only document what's actually implemented

### Common Tasks Reference

**Creating a new page route:**
- Add `.razor` file in `Components/Pages/`
- Set appropriate render mode (Static SSR default, InteractiveServer only if needed)
- Register route via `<Router App="@Routes" RouteData="@routeData">` or `AddRazorPages()` in Program.cs

**Adding a data entity:**
- Create `.cs` file in `Data/Entities/`
- Add DbSet to `AppDbContext` with navigation properties as needed
- Run migration (automatic on startup, or via CLI)

**Registering a service:**
- Create class in `Services/`
- Register in `Program.cs` builder.Services section
- Document in `STATE.md` once implemented

## External References

- `.ai/CONTEXT.md` — Architecture rules and coding conventions
- `.ai/STEP*.md` — Step-by-step implementation specifications
- `deploy/DEPLOY.md` — Production deployment runbook (after Step 8)
