# AGENTS.md

This file provides guidance to AI models when working with code in this repository.

## Project Overview

`AuctioneerStats` is a self-hosted ASP.NET Core Blazor Web App that extracts and displays statistics from Auctioneer save files (`Auc-ScanData.lua`). It runs as a systemd service on bare-metal Linux servers.

## Tech Stack

Refer to the `.ai/CONTEXT.md` file for technical details.

## Project Structure

```
AuctioneerStats/
\u251c\u2500\u2500 .ai/                    # Agent step files for sequential development
\u2502   \u251c\u2500\u2500 STATE.md           # Current implementation state summary
\u2502   \u251c\u2500\u2500 CONTEXT.md         # Architecture rules and coding conventions
\u2502   \u2514\u2500\u2500 STEP*.md           # Step-by-step implementation specs (STEP1-8)
\u251c\u2500\u2500 Components/            # Blazor components
\u2502   \u251c\u2500\u2500 Layout/           # MainLayout, NavMenu
\u2502   \u251c\u2500\u2500 Pages/            # Routable pages (Home, Upload, etc.)
\u2502   \u2514\u2500\u2500 Shared/           # Reusable UI components
\u251c\u2500\u2500 Data/                 # EF Core context and migrations
\u251c\u2500\u2500 Services/             # Business logic and background workers
\u251c\u2500\u2500 wwwroot/              # Static assets
\u251c\u2500\u2500 wwwroot/css           # CSS style
```

## Large Test Fixtures
- `TestData` contains 20MB test datasets. **Do not attempt to read or print these files!**
- When running tests, use quiet flags so verbose output does not flood context.

## Development Workflow

### Sequential Step Implementation

The project is built incrementally through steps defined in `.ai/STEP*.md`:

1. **Read the current state:** Start with `.ai/STATE.md` and check the current workspace code as needed.
2. **Read the next step:** Use the current implementation state to identify the first incomplete step, then read its `.ai/STEP[N].md` for requirements.
3. **Implement the step:** Follow requirements in `.ai/STEP[N].md`, creating/updating files as needed
4. **Update the state:** Record changes to the implementation in `.ai/STATE.md` before finishing the task.

**Important:** Steps must be completed sequentially. Do not implement Step N+1 features until Step N is complete and reflected in `STATE.md`.

### Key Directories & Files by Phase

| Phase | Files to Create/Update |
|-------|------------------------|
| Scaffolding (Step 1) | `Program.cs`, `Data/AppDbContext.cs`, `appsettings.json`, "wwwroot/*", "wwwroot/css/*", `Components/Layout/MainLayout.razor`, `Components/Pages/Home.razor` |
| Services (Steps 2-3) | `Services/*`, `Data/Entities/*`, additional DbContext DbSets |
| Pages (Step 4) | `Components/Pages/*` for routes like `/upload`, `/dashboard` |
| Production (Steps 6-8) | `deploy/` folder with systemd, Caddy/Nginx configs, health checks |

### Common Commands

**Build & Run:**
```bash
# Development
dotnet build
dotnet run

# Release publish
dotnet publish -c Release -r linux-x64 --self-contained true -o ./publish
```

**Database Migrations:**
The app applies migrations at startup under the [database replacement policy](.ai/CONTEXT.md#database-replacement-policy). Generate a migration from the repository root with:
```bash
dotnet ef migrations add <Name> --project AuctioneerStats/AuctioneerStats.csproj --output-dir Data/Migrations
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

- **Application and storage:** Keep all dates and times in UTC (`DateTime.UtcNow`, `DateTimeOffset.UtcNow`).
- **Presentation:** Convert to the user's browser timezone only in the Blazor UI layer.
- **Clock format.** Use the 24-hour clock for all times shown in Markdown and in the user interface. Use `HH:mm`, or `HH:mm:ss` when seconds are needed.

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

- **Authentication:** Project will be ran in sandbox, so no authentication is required.
- **.NET 10 Features:** Uses C# 14 primary constructors, top-level statements in `Program.cs`.

## State Tracking Documentation

Use only `.ai/STATE.md` and the code in the current workspace to determine what has been implemented and which steps are complete. Read `.ai/STATE.md` first. If it conflicts with the current code, verify the implementation in the workspace and correct the state file. Do not consult Git history, other branches, or remote refs to determine project state or progress. Use `.ai/STEP*.md` for implementation requirements.

When you change the implementation, update `.ai/STATE.md` in the same task and reread it before finishing. Record the actual changes to completed steps, entities, services, routes, tests, or configuration as applicable. Keep planned work in the step specs.

## Agent Instructions

### Before Making Changes

1. Read `.ai/STATE.md` and verify details against the current workspace code as needed.
2. Use those sources to identify the first incomplete step.
3. Read the relevant step spec before writing code.
4. Only create files that don't exist; update existing files using Edit()

### During Implementation

- **Token Efficiency:** Output complete code only for new files or specific sections being modified

### Common Tasks Reference

**Creating a new page route:**
- Add `.razor` file in `Components/Pages/`, specify route using `@page` directive in this file.
- Set appropriate render mode (Static SSR default, InteractiveServer only if needed)

**Adding a data entity:**
- Create `.cs` file in `Data/Entities/`
- Add DbSet to `AppDbContext` with navigation properties as needed
- Run migration (automatic on startup, or via CLI)

**Registering a service:**
- Create class in `Services/`
- Register in `Program.cs` builder.Services section
- Document in `STATE.md` once implemented

## External References

- `.ai/CONTEXT.md` \u2014 Architecture rules and coding conventions
- `.ai/STEP*.md` \u2014 Step-by-step implementation specifications
