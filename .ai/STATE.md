# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Include only schemas, signatures, routes, and config keys. Identify the completed step.

## 1. Current Status

- **Last Completed Step:** [Step 1.2](STEP1-2.md)
- **Solution / Project Name:** `WoWAHStats`
- **Build & Run Status:** .NET 10 solution builds. File-backed startup and in-memory SQLite integration tests pass in `AutoTest`, including simulated Battle.net sign-in and SignalR circuit protection.

## 2. Configuration

- `Storage:DataDirectory` uses `./data` relative to the app content root in development and `/var/lib/wowahstats` in production. Holds `wowahstats.db` and Data Protection keys in `keys/`.
- `ClientID` and `ClientSecret` in the web app's .NET User Secrets select the shared OAuth registration in development. A complete `BattleNet:ClientId` and `BattleNet:ClientSecret` pair takes precedence when configured.
- `BattleNet:AllowedGuilds` matches character IDs from the regional WoW: Forever account profile to guild rosters. The default is EU ruleset `15`, guild `moonglade-tea-co`.
- `BattleNet:UserIdHashSecret` supplies the HMAC-SHA256 key for account IDs. Set a deployment-specific secret before the first deployed sign-in and keep it stable.
- The OAuth registration uses the public HTTPS callback at `/oauth2redirect`. The app uses the scheme forwarded by the trusted loopback proxy. The development HTTP profile uses `http://localhost:5070/oauth2redirect`.

## 3. Database Schema

- `AppDbContext.BattleNetUsers` maps to `BattleNetUser` with one required `TEXT` primary key, `Id`, derived from the Battle.net subject by HMAC-SHA256.
- Startup applies `20261211130446_InitialBaseline` followed by `20261211133019_AddBattleNetUser`.
- `DatabaseInitializer.InitializeAsync` validates migration history and enables WAL for file-backed SQLite. Shared in-memory test databases apply the same migrations.

## 4. Services & Background Workers

- `IDbContextFactory<AppDbContext>` (singleton) creates SQLite contexts with foreign keys enabled.
- `BattleNetOAuthHandler` exchanges the authorization code and verifies guild membership with `BattleNetApi`. `BattleNetAccounts` creates and deletes local accounts.
- `BattleNetSessions` holds access tokens, expiry, and last successful verification time in memory. HTTP authentication and Blazor circuit guards share the 15-minute on-demand guild check. Session revocation disconnects associated Blazor connections.
- The web host registers Data Protection, static SSR with Interactive Server support, and systemd integration. No background workers are registered.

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

## 7. Known Constraints / Pending Decisions

- Live Battle.net verification requires a manual sign-in with the configured client registration. Scan parsing and upload handling are pending.
