# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Include only schemas, signatures, routes, and config keys. Identify the completed step.

## 1. Current Status

- **Last Completed Step:** [Step 1.1](STEP1-1.md)
- **Solution / Project Name:** `WoWAHStats`
- **Build & Run Status:** .NET 10 solution builds. File-backed startup and in-memory SQLite integration tests pass in `AutoTest`.

## 2. Configuration

- `Storage:DataDirectory` uses `./data` relative to the app content root in development and `/var/lib/wowahstats` in production. Holds `wowahstats.db` and Data Protection keys in `keys/`.
- `BattleNet:AllowedGuilds` configures EU ruleset `15` guild `moonglade-tea-co`. No runtime consumer yet.
- `BattleNet:UserIdHashSecret` is declared in both web app appsettings files. No runtime consumer yet.

## 3. Database Schema

- `AppDbContext.BattleNetUsers` maps to `BattleNetUser` with one required `TEXT` primary key, `Id`, supplied by the caller.
- Startup applies `20261211130446_InitialBaseline` followed by `20261211133019_AddBattleNetUser`.
- `DatabaseInitializer.InitializeAsync` validates migration history before applying migrations and verifies SQLite WAL mode.

## 4. Services & Background Workers

- `IDbContextFactory<AppDbContext>` (singleton) creates SQLite contexts with foreign keys enabled.
- The web host registers Data Protection, static SSR with Interactive Server support, and systemd integration. No background workers are registered.

## 5. UI Pages & Routes

- `/` (`Home.razor`, Static SSR) renders the placeholder dashboard metrics and empty state.
- `/Error` and `/not-found` (Static SSR) render error pages. Both upload links point at `/upload`, which returns 404.

## 6. Key Files & Folder Map

- `WoWAHStats/Program.cs` configures the host, forwarded headers, storage, and database startup.
- `Core/Data/` contains the EF Core context, initializer, and migrations.
- `WoWAHStats/Components/Layout/MainLayout.razor` and `WoWAHStats/wwwroot/css/app.css` provide the shared dark dashboard shell.
- `AutoTest/StartupHttpTests.cs` covers the dashboard, fresh and baseline database startup, WAL, restart, and unsupported databases.
- `AutoTest/BattleNetUserTests.cs` covers duplicate keys and deletion using the per-test migrated SQLite databases from `AutoTest/Utils/TestDbContextFactory.cs`.

## 7. Known Constraints / Pending Decisions

- Authentication, scan parsing, and upload handling are pending.
