# Solution Context & Architecture Rules

## 1. Core Tech Stack
- **Framework:** ASP.NET Core 10 (.NET 10 SDK)
- **Language:** C# 14 (`<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`)
- **UI Framework:** Blazor Web App (.NET 10) using Static SSR by default and `@rendermode InteractiveServer` (or `InteractiveAuto`) only on components requiring interactivity.
- **Database:** SQLite with Entity Framework Core 10 (`Microsoft.EntityFrameworkCore.Sqlite`).
- **No Authentication:** The Web App will be ran in a sandbox, so no authentication is required.
- **Styling:** Vanilla CSS (defined in `Styles/app.css`, served from `wwwroot/css/app.css`). Dark-mode-first palette using CSS custom properties (`--bg-canvas: #0f172a`, `--bg-card: #1e293b`, `--accent-gold: #FFA500`). Utility classes for spacing, flexbox, typography, and responsive breakpoints. No build tools or external dependencies required.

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
- **Async & Cancellation:** Use `async`/`await` for all I/O and database calls, passing `CancellationToken` where applicable.
- **Database Migrations:** Apply EF Core migrations automatically on startup (or via a CLI flag `--migrate`) to simplify single-binary deployments on Linux.

## 4. Timezone & Timestamp Handling Rule
**All timestamps stored in database must be `DateTime` or `DateTimeOffset`, never Unix epoch integers.**
- Parse Unix epoch seconds from source Lua files (e.g., Auctioneer save data) using `DateTimeOffset.FromUnixTimeSeconds(unixTimestamp).Utc.DateTime` for database storage
- Store all `DateTime` values as UTC (not `Kind = Local`)
- SQLite stores `DateTime` with `.Kind` metadata; use `DateTime.UtcNow` or `DateTimeOffset.UtcNow` in services
- Convert timestamps to browser-local time only in Blazor UI presentation layer using `DateTime.SpecifyKind(value, TimeZoneInfo.FindSystemTimeZoneById(userTimezone)).ToLocalTime()`
- Never use `DateTime.Now` in business logic - always use UTC-aware methods

## 5. Database Access Patterns
- **Blazor Data Access:** Inject `IDbContextFactory<AppDbContext>` (never scoped `DbContext` directly) inside Interactive Blazor components to avoid concurrency and circuit lifetime issues.
- **Component Structure:** Keep `@code` blocks concise; extract business logic into injected services. Use `.razor.css` for component-scoped styles when needed.

## 6. Solution and Project Structure
Organize into two projects, and by feature to keep files discoverable and minimize context needed per prompt:
- `/AutioneerStats` - Root project with all functionality
  - `/Components`
    - `/Layout` – `MainLayout.razor`, `NavMenu.razor`
    - `/Pages` – Routable `@page` components grouped by feature
    - `/Shared` – Reusable UI components
  - `/Data` – `AppDbContext.cs`, entity models, and `/Migrations`
  - `/Services` – Business logic, background workers (`BackgroundService`), and data access services
  - `/wwwroot` – Static assets (CSS, JS, favicons)
- `/AuctioneerStats.Test` - Project with automated tests, references `AuctioneerStats`

## 7. Layout Architecture (Critical Rule)

**Blazor Web App layout inheritance is explicit, not automatic.** Unlike Blazor Server where every page automatically wraps in a shared layout, **Blazor Web App requires pages to explicitly opt-in** to a shared layout by adding `@inherits LayoutComponentBase` at the top of each `.razor` file that should use `MainLayout`.

The rendering flow is:
```
App.razor (defines <Routes> and routes) 
  → MainLayout.razor (shared shell: navbar, footer, status pill)
    → @Body (content from page component)
      → Home.razor content (KPI cards, upload CTA, etc.)
```

**Key Rules:**
1. **Explicit Inheritance Required**: Add `@inherits LayoutComponentBase` to any page that should render inside `MainLayout`. Without this, the page renders in a minimal wrapper without navbar/footer.
2. **Using Directive (Optional)**: Also add `@using YourApp.Components.Layout` for clarity (not strictly required since `@inherits` brings the namespace).
3. **Per-Page Opt-In**: The scaffolding creates pages without layouts by default. Always check and update each new page when you create it.
4. **MainLayout Always Has @Body**: `MainLayout.razor` should never change its structure — it must always render the navbar, footer/status pill, and `@Body`.

**Example of correct layout wiring:**
```razor
@page "/"
@inherits LayoutComponentBase  // <-- This is essential for Blazor Web App

<div>...</div>
```

**Why this matters:** Without explicit layout inheritance, your pages will appear broken (no navbar, no brand, missing global styles) — even though the layout files exist and are correct. This is a common pitfall when working with Blazor Web App templates.

## 8. AI Execution Rules
- **Step Order:** Steps must be completed sequentially (Step 1 → Step 2 → ... → Step 8). Do not implement Step N+1 features until Step N is complete and `STATE.md` reflects the new state.
- **Step Location:** All step specifications are in `.ai/STEP*.md` files within the repository root. Read `.ai/STEP[N].md` to understand what that step delivers; do not infer requirements from other sources.
- **Token Efficiency:** Output complete code only for new files or specific sections being modified. Summarize unchanged code clearly.
- **State Tracking:** At the end of every step, update `STATE.md` to reflect the CURRENT implementation state (not a template): list actual entities in `AppDbContext`, actual services registered, actual routes defined, and actual config keys used—not placeholders or "to be added" entries.
