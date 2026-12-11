# Solution Context & Architecture Rules

## 1. Core Tech Stack
- **Framework:** ASP.NET Core 10 (.NET 10 SDK)
- **Language:** C# 14 (`<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`)
- **UI Framework:** Blazor Web App (.NET 10) using Static SSR by default and `@rendermode InteractiveServer` (or `InteractiveAuto`) only on components requiring interactivity.
- **Database:** SQLite with Entity Framework Core 10 (`Microsoft.EntityFrameworkCore.Sqlite`).
- **User Access Control:** The Blazor web app uses OAuth to link Battle.net accounts for user access control.
- **Styling:** Vanilla CSS (defined in `Styles/app.css`, served from `wwwroot/css/app.css`). Dark-mode-first palette using CSS custom properties (`--bg-canvas: #0f172a`, `--bg-card: #1e293b`, `--accent-gold: #FFA500`). Utility classes for spacing, flexbox, typography, and responsive breakpoints. No build tools or external dependencies required.

## 2. Self-Hosting & Linux Deployment Constraints
- **Target Environment:** Bare-metal Linux server managed as a `systemd` service.
- **Systemd Integration:** Include `Microsoft.Extensions.Hosting.Systemd` and call `.UseSystemd()` on the host builder so `systemd` lifecycle notifications (`sd_notify`) and journald logging work natively.
- **Reverse Proxy:** Runs behind a nginx reverse proxy. Configure `ForwardedHeadersOptions` (`XForwardedFor` and `XForwardedProto`) and ensure WebSockets are supported for Blazor Interactive Server SignalR circuits.
- **Data Persistence Paths:** Store the SQLite database file (`.db`), Data Protection keys (`PersistKeysToFileSystem`), and any uploaded files in a configurable data directory (e.g., `/var/lib/<appname>/` in production, `./data/` in development) outside the application binaries.
- **SQLite Concurrency:** Enable Write-Ahead Logging (`PRAGMA journal_mode=WAL;`) on startup to prevent database lock errors during concurrent reads/writes.
- **Local Infrastructure:** Use local file storage, SQLite, and `IMemoryCache`. External integrations cover game data import and Battle.net account linking.

## 3. Coding Conventions & .NET 10 Patterns
- **Entry Point:** Modern top-level statements in `Program.cs` (no `Startup.cs`).
- **Dependency Injection:** Use C# primary constructors for services, components, and endpoints.
- **Async & Cancellation:** Use `async`/`await` for all I/O and database calls, passing `CancellationToken` where applicable.
- **Error Messages:** Write technically descriptive exception messages that identify what failed and provide relevant context for debugging. Translate exceptions into appropriate user-facing messages in the presentation layer.

### Copper Amounts

- Store monetary amounts as integer copper. When a calculation produces a whole-copper result, round any fractional amount away from zero. Use the ceiling for positive amounts and the floor for negative amounts. For example, `1.1` copper becomes `2` and `-1.1` becomes `-2`. Whole-copper amounts stay the same.
- Use `decimal` copper amounts for monetary calculations, including intermediate results. Round to whole copper at the storage or display boundary. Use the unrounded values for further calculations.
- Display monetary amounts in the UI with `WowMoney` as gold (`g`), silver (`s`), and copper (`c`). One silver equals 100 copper, and one gold equals 100 silver (10,000 copper). For example, 12,345 copper displays as `1g 23s 45c`. Use a single leading minus sign for negative amounts. [WoW currency display](STEP3-5.md)

### Auction Scan History

- Each imported file represents a view of the auction house at its UTC scan time. `ImportedFile.LatestScannedAt` stores that time, and `AuctionEntry.LastScannedTimestamp` copies it onto each listing in the file. `AuctionEntry.ScannedTimestamp` records when the individual listing was scanned.
- For snapshot and slot price statistics, each import contributes one snapshot per faction and item with eligible listings. The intraday chart also includes successful snapshots covering the faction with zero eligible listings for the item. Use `ImportedFileId` to identify the snapshot and the file's scan time to place it in the time series. A WoW auction that appears in multiple imports contributes to each import's snapshot. Distinct imports at the same scan time count separately.
- UTC slots include their start and exclude their end. A scan on a shared boundary belongs to the slot that starts at that time. [Snapshot and UTC slot statistics](STEP3-1.md)

### Downloaded Data Retention

- Timestamp all persisted downloaded data in UTC, directly or through its parent import record. Each download expires after 30 days. The hourly cleanup deletes data that expires by its next scheduled run. [Step 1.6](STEP1-6.md)

### Median Across Observations

- Sort the observations by the value being aggregated. For an odd count, use the middle value.
- For an even count, use the two middle values. When both observations have positive underlying quantities, use those quantities as weights. For middle values `a` and `b` with quantities `qa` and `qb`, calculate `(a × qa + b × qb) / (qa + qb)`. When either observation lacks a positive quantity, use the arithmetic mean `(a + b) / 2`.
- Apply the whole-copper rounding rule when storing or displaying a monetary median.

### Integration Tests

- Add or update automated integration tests in `AutoTest` whenever a step adds or changes behavior that spans HTTP and the database. Start the real app with `WebApplicationFactory<Program>` and send requests through its in-process `TestServer` client. Assert observable responses and persisted outcomes relevant to the change.
- Use the real SQLite provider with foreign keys enabled and apply the application's EF Core migrations. Give each test a uniquely named, shared in-memory database and keep one connection open for the test's lifetime so the app can create its own `DbContext` instances.
- Keep Data Protection keys in memory. Use small synthetic inputs and the app's registered services to prepare data when the workflow has no HTTP endpoint. Reuse the test host setup from [AuctionPageHttpTests.cs](../AutoTest/AuctionPageHttpTests.cs) as the suite grows.
- Use file-backed integration tests for database replacement and WAL. Use browser tests for behavior that depends on Blazor interactivity or JavaScript.

<a id="database-replacement-policy"></a>

### Database Migration Policy

- Include an EF Core migration in every step that changes the SQLite schema. Apply the migrations through app startup.
- Starting with Step 3.10, apply pending migrations in place for databases on the supported migration chain. Preserve existing auction, import, and catalog data. An older migration can invalidate derived caches when its schema changes.
- If the applied migration history does not match the supported chain, stop startup and leave the database intact.

## 4. Timezone & Timestamp Handling Rule

**UTC is the only timezone permitted in the database. Every stored date and time value must be UTC, including date and time components stored separately. Use UTC throughout the app and convert to the user's local timezone only in the Blazor presentation layer.**

- Use `DateTime.UtcNow` or `DateTimeOffset.UtcNow` for the current instant. Keep comparisons, calculations, service results, and cached values in UTC.
- Convert Lua epoch seconds at the parsing boundary with `DateTimeOffset.FromUnixTimeSeconds(unixTimestamp)`. Use `.UtcDateTime` when the destination type is `DateTime`.
- Normalize incoming values to UTC before writing them. Persist `DateTime` values with `Kind == DateTimeKind.Utc` and `DateTimeOffset` values with `Offset == TimeSpan.Zero`.
- Set `Kind` to `DateTimeKind.Utc` for every `DateTime` materialized from SQLite. Use an EF Core read converter with `DateTime.SpecifyKind(value, DateTimeKind.Utc)` to restore the UTC metadata without changing the stored value.
- In Blazor, resolve the browser's timezone ID from `Intl.DateTimeFormat().resolvedOptions().timeZone`. Convert for display with `TimeZoneInfo.ConvertTimeFromUtc(utcValue, userTimeZone)` for a UTC `DateTime` or `TimeZoneInfo.ConvertTime(utcValue, userTimeZone)` for a `DateTimeOffset`. Use `TimeZoneInfo.Utc` until the browser timezone is available or if it cannot be resolved, and label the displayed fallback as UTC.
- When a user selects a local calendar interval, convert its start and end separately to UTC in the presentation layer before requesting data. Use the timezone rules applicable to each boundary's date.

## 5. Database Access Patterns
- **Blazor Data Access:** Inject `IDbContextFactory<AppDbContext>` (never scoped `DbContext` directly) inside Interactive Blazor components to avoid concurrency and circuit lifetime issues.
- **Component Structure:** Keep `@code` blocks concise; extract business logic into injected services. Use `.razor.css` for component-scoped styles when needed.

## 6. Solution and Project Structure

`WoWAHStats.sln` contains four projects with the following responsibilities.

| Project | Responsibility |
| --- | --- |
| `AutoTest` | xUnit tests for `Core`, `Importer`, and `WoWAHStats`. |
| `Core` | Shared application functionality, including statistics calculations, Entity Framework Core classes, and data access. |
| `Importer` | A `BackgroundService` that periodically imports data from the Battle.net Community API. |
| `WoWAHStats` | The Blazor web frontend, including OAuth account linking with Battle.net for user access control. |

Organize the web frontend by feature. `WoWAHStats/Components/Layout` contains the shared layout and navigation, `WoWAHStats/Components/Pages` contains routable pages, and `WoWAHStats/Components/Shared` contains reusable UI components. Keep static assets in `WoWAHStats/wwwroot`.

## 7. Layout Architecture

Apply `MainLayout` to routed pages through the `RouteView` in `Components/Routes.razor`.

```razor
<RouteView RouteData="routeData" DefaultLayout="typeof(Layout.MainLayout)" />
```

- Define the shared layout in `Components/Layout/MainLayout.razor` with `@inherits LayoutComponentBase` and render the routed page through `@Body` inside the shared shell.
- Routable pages use the router default through their `@page` directive. A page that needs a different layout can use `@layout` to name it.

## 8. AI Execution Rules
- **Step Order:** Complete [Step 1](STEP1.md), [Step 1.1](STEP1-1.md), [Step 1.2](STEP1-2.md), [Step 1.3](STEP1-3.md), [Step 1.4](STEP1-4.md), [Step 1.5](STEP1-5.md), [Step 1.6](STEP1-6.md), then [Step 2](STEP2.md) and its follow-ups. Continue in roadmap order through Step 8. Finish each step and record its implementation in `STATE.md` before starting the next one.
- **Step Location:** All step specifications are in `.ai/STEP*.md` files within the repository root. Read `.ai/STEP[N].md` to understand what that step delivers; do not infer requirements from other sources.
- **Token Efficiency:** Output complete code only for new files or specific sections being modified. Summarize unchanged code clearly.
- **State Tracking:** At the end of every step, update `STATE.md` to reflect the CURRENT implementation state (not a template): list actual entities in `AppDbContext`, actual services registered, actual routes defined, and actual config keys used—not placeholders or "to be added" entries.
