# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Include only schemas, signatures, routes, and config keys. Identify the completed step.

## 1. Current Status

- **Last Completed Step:** [Step 1.4](STEP1-4.md)
- **Solution / Project Name:** `WoWAHStats`
- **Build & Run Status:** .NET 10 Release build and all 30 tests pass. Live EU auction indexes for rulesets `1` and `15` listed the same 15 houses. House `123` returned matching commodity data through both rulesets. House `112` returned a links-only empty commodity response through ruleset `15`. The sampled endpoints provided `Last-Modified` and returned HTTP 304 to conditional requests.

## 2. Configuration

- `Storage:DataDirectory` uses `./data` relative to the app content root in development and `/var/lib/wowahstats` in production. Holds `wowahstats.db` and Data Protection keys in `keys/`.
- `ClientID` and `ClientSecret` in the web app's .NET User Secrets select the OAuth registration shared by sign-in and the importer. A complete `BattleNet:ClientId` and `BattleNet:ClientSecret` pair takes precedence when configured.
- `BattleNet:AllowedGuilds` matches character IDs from the regional WoW: Forever account profile to guild rosters. The default is EU ruleset `15`, guild `moonglade-tea-co`.
- `BattleNet:UserIdHashSecret` supplies the HMAC-SHA256 key for account IDs. Set a deployment-specific secret before the first deployed sign-in and keep it stable.
- The OAuth registration uses the public HTTPS callback at `/oauth2redirect`. The app uses the scheme forwarded by the trusted loopback proxy. The development HTTP profile uses `http://localhost:5070/oauth2redirect`.

## 3. Database Schema

- `AppDbContext.BattleNetUsers` maps to `BattleNetUser` with one required `TEXT` primary key, `Id`, derived from the Battle.net subject by HMAC-SHA256.
- `BattleNetUserDomains` has the composite key `(UserId, Region, Ruleset)` and a cascading foreign key to `BattleNetUser`.
- `AppDbContext.AuditEvents` maps to `AuditEvent` with an auto-incrementing integer key, `TimestampUtc` (`DateTimeOffset`), `Origin`, and `Message`.
- `AuctionHouseIndexes` stores the queried region and ruleset and UTC download time. `AuctionHouseIndexEntry` stores house ID and returned English name per index.
- `CommoditySnapshots` stores region, ruleset, house ID, mapped house name, UTC download time, optional upstream UTC time from `Last-Modified`, and optional ETag. `CommodityObservations` stores total posted quantity per snapshot, item ID, and integer unit price in copper. Deleting an index or snapshot cascades to its entries.
- `AuctionImportCycles` stores cycle start, finish, and status. `AuctionHouseImports` stores each attempt's domain, house, status, HTTP code, listing and observation counts, downloaded bytes, and elapsed milliseconds. Deleting a cycle cascades to its attempts.
- Startup applies migrations through `20261211203148_AddAuctionImportHistory`, including `20261211194410_AddBattleNetUserDomains` and `20261211195242_AddAuctionSnapshots`.
- `DatabaseInitializer.InitializeAsync` validates migration history and enables WAL for file-backed SQLite. Shared in-memory test databases apply the same migrations.

## 4. Services & Background Workers

- `IDbContextFactory<AppDbContext>` (singleton) creates SQLite contexts with foreign keys enabled.
- `BattleNetOAuthHandler` exchanges the authorization code and verifies guild membership with `BattleNetApi`. `BattleNetAccounts` creates and deletes local accounts and synchronizes their verified domains on sign-in and session rechecks.
- `BattleNetSessions` holds access tokens, expiry, and last successful verification time in memory. HTTP authentication and Blazor circuit guards share the 15-minute on-demand guild check. Session revocation disconnects associated Blazor connections.
- The web host registers `BattleNetAuctionWorker` from `Importer`. It reads distinct saved guild domains on startup and every 30 minutes, refreshes the regional auction-house indexes when due, and appends changed commodity snapshots. It uses one application token in memory per active cycle and writes UTC audit events with origin `Importer`.
- `AuctionImportHistory` reads structured cycles and their house attempts from SQLite.
- The web host registers Data Protection, static SSR with Interactive Server support, and systemd integration.

## 5. UI Pages & Routes

- `/sign-in` renders the privacy policy alongside the sign-in link and shows a retry message if Battle.net verification is unavailable. `/sign-in/battle-net` and `/oauth2redirect` handle OAuth.
- `/` (`Home.razor`, Static SSR) renders the protected dashboard.
- The protected pages' shared menu bar has a Sign out button that posts to `/sign-out` with an antiforgery token.
- `/account` has antiforgery-protected POST actions at `/sign-out` and `/account/delete`. Deleting an account revokes all of its sessions.
- `/privacy` renders the privacy policy after sign-in. Both privacy policy views disclose storage of verified guild regions and rulesets.
- `/import-history` (Static SSR) shows the last 30 days of auction import cycles, newest first, with 50 cycles per page and expandable per-house results.
- `/Error` and `/not-found` (Static SSR) render error pages. Both upload links point at `/upload`, which returns 404.

## 6. Key Files & Folder Map

- `WoWAHStats/Program.cs` configures the host, forwarded headers, storage, and database startup.
- `WoWAHStats/Authentication/` contains the Battle.net OAuth, account, session, and Blazor authorization code.
- `Core/Data/` contains the EF Core context, initializer, and migrations.
- `WoWAHStats/Components/Layout/MainLayout.razor` and `WoWAHStats/wwwroot/css/app.css` provide the shared dark dashboard shell.
- `AutoTest/StartupHttpTests.cs` covers the dashboard, fresh and baseline database startup, WAL, restart, and unsupported databases.
- `AutoTest/BattleNetAuthenticationTests.cs` covers sign-in, verified domain updates, proxy callback URLs, session expiry, account deletion, and circuit revocation using simulated Battle.net responses.
- `AutoTest/BattleNetUserTests.cs` covers duplicate keys and deletion using the per-test migrated SQLite databases from `AutoTest/Utils/TestDbContextFactory.cs`.
- `AutoTest/ImporterAuctionTests.cs` covers application credentials, index discovery and refresh, expiry and fallback, regional house selection, snapshot storage, HTTP validators, and request throttling.
- `AutoTest/AuctionImportHistoryHttpTests.cs` covers access control, pagination, the 30-day window, and display of house metrics.

## 7. Known Constraints / Pending Decisions

- Structured import history starts with the migrations in this step. Earlier import text events remain available in `AuditEvent`.
- Live guild membership verification requires a manual sign-in with the configured client registration. Physical expiry cleanup is pending Step 1.6. Scan parsing and upload handling are pending.
