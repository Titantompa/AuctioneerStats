# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Include only schemas, signatures, routes, and config keys. Identify the completed step.

## 1. Current Status

- **Last Completed Step:** [Step 1.3](STEP1-3.md)
- **Solution / Project Name:** `WoWAHStats`
- **Build & Run Status:** .NET 10 Release build and all 26 tests pass. The live EU Titles Index returned HTTP 200 with an application token and namespace `static-forever-eu`.

## 2. Configuration

- `Storage:DataDirectory` uses `./data` relative to the app content root in development and `/var/lib/wowahstats` in production. Holds `wowahstats.db` and Data Protection keys in `keys/`.
- `ClientID` and `ClientSecret` in the web app's .NET User Secrets select the OAuth registration shared by sign-in and the importer. A complete `BattleNet:ClientId` and `BattleNet:ClientSecret` pair takes precedence when configured.
- `BattleNet:AllowedGuilds` matches character IDs from the regional WoW: Forever account profile to guild rosters. The default is EU ruleset `15`, guild `moonglade-tea-co`.
- `BattleNet:UserIdHashSecret` supplies the HMAC-SHA256 key for account IDs. Set a deployment-specific secret before the first deployed sign-in and keep it stable.
- The OAuth registration uses the public HTTPS callback at `/oauth2redirect`. The app uses the scheme forwarded by the trusted loopback proxy. The development HTTP profile uses `http://localhost:5070/oauth2redirect`.

## 3. Database Schema

- `AppDbContext.BattleNetUsers` maps to `BattleNetUser` with one required `TEXT` primary key, `Id`, derived from the Battle.net subject by HMAC-SHA256.
- `AppDbContext.AuditEvents` maps to `AuditEvent` with an auto-incrementing integer key, `TimestampUtc` (`DateTimeOffset`), `Origin`, and `Message`.
- Startup applies `20261211130446_InitialBaseline`, `20261211133019_AddBattleNetUser`, and `20261211164652_AddAuditEvent`.
- `DatabaseInitializer.InitializeAsync` validates migration history and enables WAL for file-backed SQLite. Shared in-memory test databases apply the same migrations.

## 4. Services & Background Workers

- `IDbContextFactory<AppDbContext>` (singleton) creates SQLite contexts with foreign keys enabled.
- `BattleNetOAuthHandler` exchanges the authorization code and verifies guild membership with `BattleNetApi`. `BattleNetAccounts` creates and deletes local accounts.
- `BattleNetSessions` holds access tokens, expiry, and last successful verification time in memory. HTTP authentication and Blazor circuit guards share the 15-minute on-demand guild check. Session revocation disconnects associated Blazor connections.
- The web host registers `BattleNetConnectivityWorker` from `Importer`. It checks the EU Titles Index on startup and every five minutes with a fresh application token and writes UTC audit events with origin `Importer`. Token material is discarded after each attempt.
- The web host registers Data Protection, static SSR with Interactive Server support, and systemd integration.

## 5. UI Pages & Routes

- `/sign-in` renders the privacy policy alongside the sign-in link and shows a retry message if Battle.net verification is unavailable. `/sign-in/battle-net` and `/oauth2redirect` handle OAuth.
- `/` (`Home.razor`, Static SSR) renders the protected dashboard.
- The protected pages' shared menu bar has a Sign out button that posts to `/sign-out` with an antiforgery token.
- `/account` has antiforgery-protected POST actions at `/sign-out` and `/account/delete`. Deleting an account revokes all of its sessions.
- `/privacy` renders the privacy policy after sign-in.
- `/Error` and `/not-found` (Static SSR) render error pages. Both upload links point at `/upload`, which returns 404.

## 6. Key Files & Folder Map

- `WoWAHStats/Program.cs` configures the host, forwarded headers, storage, and database startup.
- `WoWAHStats/Authentication/` contains the Battle.net OAuth, account, session, and Blazor authorization code.
- `Core/Data/` contains the EF Core context, initializer, and migrations.
- `WoWAHStats/Components/Layout/MainLayout.razor` and `WoWAHStats/wwwroot/css/app.css` provide the shared dark dashboard shell.
- `AutoTest/StartupHttpTests.cs` covers the dashboard, fresh and baseline database startup, WAL, restart, and unsupported databases.
- `AutoTest/BattleNetAuthenticationTests.cs` covers sign-in, guild checks, proxy callback URLs, session expiry, account deletion, and circuit revocation using simulated Battle.net responses.
- `AutoTest/BattleNetUserTests.cs` covers duplicate keys and deletion using the per-test migrated SQLite databases from `AutoTest/Utils/TestDbContextFactory.cs`.
- `AutoTest/ImporterConnectivityTests.cs` covers application credential selection, the Titles Index request, and the audit trail for successful and failed checks.

## 7. Known Constraints / Pending Decisions

- Live guild membership verification requires a manual sign-in with the configured client registration. Scan parsing and upload handling are pending.
