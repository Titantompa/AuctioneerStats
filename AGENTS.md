# AGENTS.md

This file provides guidance to AI models when working with code in this repository.

## Project Overview

`WoWAHStats` is a self-hosted ASP.NET Core Blazor Web App that extracts and displays statistics from Auctioneer save files (`Auc-ScanData.lua`). It runs as a systemd service on bare-metal Linux servers.

### Product focus

Prioritize historical market statistics and analysis. Omit current prices, stock status, and current available quantities from new views unless explicitly requested. Use listing quantities as inputs when the statistical method calls for them.

## Tech Stack

Refer to the `.ai/CONTEXT.md` file for technical details.

## Project Structure

```
WoWAHStats/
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

1. **Read the current state:** Always read `.ai/STATE.md` first to understand what's implemented
2. **Read the next step:** Read `.ai/STEP[N].md` where N is the first uncompleted step
3. **Implement the step:** Follow requirements in `.ai/STEP[N].md`, creating/updating files as needed
4. **Update STATE.md:** At step completion, update `.ai/STATE.md` with actual implementation state (not placeholders)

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
Migrations are applied automatically on startup via `Database.MigrateAsync()`. For manual migration:
```bash
dotnet ef migrations add <Name> --project Data --startup WoWAHStats/WoWAHStats.csproj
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

- **Current State:** Is always reflected in `.ai/STATE.me`.
- **No Tests Yet:** Unit tests will be added in later steps.
- **Authentication:** Starting in Step 1.2, require Battle.net sign-in and verified guild membership for application access in every environment, including the sandbox. Synthetic users are supported through the automated integration test host.
- **.NET 10 Features:** Uses C# 14 primary constructors, top-level statements in `Program.cs`.

## State Tracking Documentation

**Always read `.ai/STATE.md` before and after changes:** This file tracks the actual implementation state (entities, services, routes currently defined). Update it at the end of each step to reflect what's implemented\u2014do not leave placeholders. See `CONTEXT.md` section 4 for formatting guidelines.

## Agent Instructions

### Before Making Changes

1. Read `.ai/STATE.md` to understand current implementation state
2. Determine which step you're implementing (find first incomplete step in `.ai/STEP*.md`)
3. Read the relevant step spec before writing code
4. Only create files that don't exist; update existing files using Edit()

### During Implementation

- **When a specified approach fails:** Verify the failure, then stop the affected implementation and ask the user how to proceed. Report what failed, what you verified, and the available options and tradeoffs. Wait for the user's direction before adopting a workaround or substituting a different approach.
- **Specification changes:** Get the user's approval before editing a specification or implementing behavior that departs from it.
- **Token Efficiency:** Output complete code only for new files or specific sections being modified
- **State Tracking:** Update `STATE.md` at end of each step with CURRENT implementation state (entities, services, routes actually defined)
- **No Reuse:** Don't repeat content from STEP*.md in STATE.md \u2014 only document what's actually implemented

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
