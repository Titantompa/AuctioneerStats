# Project Context & Architecture Rules

## 1. Core Tech Stack
- **Framework:** ASP.NET Core 10 (.NET 10 SDK)
- **Language:** C# 14 (`<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`)
- **UI Framework:** Blazor Web App (.NET 10) using Static SSR by default and `@rendermode InteractiveServer` (or `InteractiveAuto`) only on components requiring interactivity.
- **Database:** SQLite with Entity Framework Core 10 (`Microsoft.EntityFrameworkCore.Sqlite`).
- **Authentication:** ASP.NET Core Identity with Cookie Authentication (local SQLite store, no external OAuth required unless specified later).
- **Styling:** Tailwind CSS v4 (standalone CLI, compiled from `Styles/app.css` to `wwwroot/css/app.css`). Dark-mode-first palette (`bg-slate-950` canvas, `bg-slate-900` cards, `border-slate-800`, `amber-400/500` primary accents, `tabular-nums` on all numeric data).

## 2. Self-Hosting & Linux Deployment Constraints
- **Target Environment:** Bare-metal Linux server managed as a `systemd` service.
- **Systemd Integration:** Include `Microsoft.Extensions.Hosting.Systemd` and call `.UseSystemd()` on the host builder so `systemd` lifecycle notifications (`sd_notify`) and journald logging work natively.
- **Reverse Proxy:** Runs behind a reverse proxy (Caddy or Nginx). Configure `ForwardedHeadersOptions` (`XForwardedFor` and `XForwardedProto`) and ensure WebSockets are supported for Blazor Interactive Server SignalR circuits.
- **Data Persistence Paths:** Store the SQLite database file (`.db`), Data Protection keys (`PersistKeysToFileSystem`), and any uploaded files in a configurable data directory (e.g., `/var/lib/<appname>/` in production, `./data/` in development) so app binary updates never wipe user data.
- **SQLite Concurrency:** Enable Write-Ahead Logging (`PRAGMA journal_mode=WAL;`) on startup to prevent database lock errors during concurrent reads/writes.
- **Zero Cloud Dependencies:** No Azure, AWS, or external SaaS dependencies. Use local file storage, SQLite, and `IMemoryCache`.

## 3. Coding Conventions & .NET 10 Patterns
- **Entry Point:** Modern top-level statements in `Program.cs` (no `Startup.cs`).
- **Dependency Injection:** Use C# primary constructors for services, components, and endpoints.
- **Blazor Data Access:** Inject `IDbContextFactory<AppDbContext>` (never scoped `DbContext` directly) inside Interactive Blazor components to avoid concurrency and circuit lifetime issues.
- **Component Structure:** Keep `@code` blocks concise; extract business logic into injected services. Use `.razor.css` for component-scoped styles when needed.
- **Async & Cancellation:** Use `async`/`await` for all I/O and database calls, passing `CancellationToken` where applicable.
- **Database Migrations:** Apply EF Core migrations automatically on startup (or via a CLI flag `--migrate`) to simplify single-binary deployments on Linux.
- **Timezones (UTC Storage, Local Presentation):** Store and query all timestamps in SQLite strictly in **UTC** (`DateTime.UtcNow`, `DateTimeOffset.UtcNow`, or UTC Unix epoch seconds). Never use `DateTime.Now` or `TimeZoneInfo.Local` in services or database queries. Convert timestamps and day/hour buckets to the user's browser timezone only in the Blazor UI presentation layer.

## 4. Project Structure
Organize by feature to keep files discoverable and minimize context needed per prompt:
- `/Components`
  - `/Layout` – `MainLayout.razor`, `NavMenu.razor`
  - `/Pages` – Routable `@page` components grouped by feature
  - `/Shared` – Reusable UI components
- `/Data` – `AppDbContext.cs`, entity models, and `/Migrations`
- `/Services` – Business logic, background workers (`BackgroundService`), and data access services
- `/wwwroot` – Static assets (CSS, JS, favicons)

## 5. AI Execution Rules
- **Step Order:** Steps must be completed sequentially (Step 1 → Step 2 → ... → Step 8). Do not implement Step N+1 features until Step N is complete and `STATE.md` reflects the new state.
- **Step Location:** All step specifications are in `.ai/STEP*.md` files within the repository root. Read `.ai/STEP[N].md` to understand what that step delivers; do not infer requirements from other sources.
- **Token Efficiency:** Output complete code only for new files or specific sections being modified. Summarize unchanged code clearly.
- **State Tracking:** At the end of every step, update `STATE.md` to reflect the CURRENT implementation state (not a template): list actual entities in `AppDbContext`, actual services registered, actual routes defined, and actual config keys used—not placeholders or "to be added" entries.

