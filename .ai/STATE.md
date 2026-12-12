# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Include only schemas, signatures, routes, and config keys. Identify the completed step.

## 1. Current Status

- **Last Completed Step:** [Step 3.5](STEP3-5.md)
- **Production Deployment:** Deployed after Step 1.5 as a Linux systemd service. Nginx runs on a separate host and proxies to port `5070`. The service uses private writable temporary directories (`PrivateTmp=true`).
- **Solution / Project Name:** `WoWAHStats`
- **Build & Run Status:** .NET 10 Release build and all 82 tests pass.

## 2. Configuration

- `Storage:DataDirectory` uses `./data` relative to the app content root in development and `/var/lib/wowahstats` in production. Holds `wowahstats.db` and Data Protection keys in `keys/`.
- `ClientID` and `ClientSecret` in the web app's .NET User Secrets select the OAuth registration shared by sign-in and the importer. A complete `BattleNet:ClientId` and `BattleNet:ClientSecret` pair takes precedence when configured.
- `BattleNet:AllowedGuilds` matches character IDs from the regional WoW: Forever account profile to guild rosters. The default is EU ruleset `15`, guild `moonglade-tea-co`.
- `BattleNet:UserIdHashSecret` supplies the HMAC-SHA256 key for account IDs. Set a deployment-specific secret before the first deployed sign-in and keep it stable.
- Kestrel defaults to `http://localhost:5070` in Development and `http://0.0.0.0:5070` in other environments. The development HTTP and HTTPS launch profiles each use port `5070`.
- The OAuth registration uses the public HTTPS callback at `/oauth2redirect`. The app honors the scheme forwarded by a trusted proxy. The development callbacks are `http://localhost:5070/oauth2redirect` and `https://localhost:5070/oauth2redirect` for the respective profiles.

## 3. Database Schema

- `AppDbContext.BattleNetUsers` maps to `BattleNetUser` with one required `TEXT` primary key, `Id`, derived from the Battle.net subject by HMAC-SHA256.
- `BattleNetUserDomains` has the composite key `(UserId, Region, Ruleset)` and a cascading foreign key to `BattleNetUser`.
- `AppDbContext.AuditEvents` maps to `AuditEvent` with an auto-incrementing integer key, `TimestampUtc` (`DateTimeOffset`), `Origin`, and `Message`.
- `AuctionHouseIndexes` stores the queried region and ruleset and UTC download time. `AuctionHouseIndexEntry` stores house ID and returned English name per index.
- `AuctionHouses` uses the composite key `(Region, HouseId)`. Snapshots and both analytics cache tables reference this key with restricted deletion.
- `CommoditySnapshots` stores region, ruleset, house ID, mapped house name, UTC download time, optional upstream UTC time from `Last-Modified`, and optional ETag. `CommodityObservations` stores total posted quantity per snapshot, item ID, and integer unit price in copper. Deleting an index or snapshot cascades to its entries.
- `ItemTimeSlotStatCache` and `ScreenerSlotStatCache` each use a `long` primary key and a unique index on `(Region, HouseId, ItemId, StartUtc, EndUtc)`. Both bounds round-trip as UTC `DateTime` values. The item cache stores whole-copper minimum, P5, P25, and median prices, snapshot count, and average listed units. The screener cache stores whole-copper hourly P5 extrema and nullable decimal spread percentage.
- `AuctionImportCycles` stores cycle start, finish, and status. `AuctionHouseImports` stores each attempt's domain, house, status, HTTP code, listing and observation counts, downloaded bytes, and elapsed milliseconds. Deleting a cycle cascades to its attempts.
- `BattleNetItems` uses `(Namespace, Locale, ItemId)` and stores name, class and subclass IDs, quality, base item level, and optional media ID. `BattleNetMedia` uses `(Namespace, Locale, MediaType, MediaId)` and stores a nullable HTTPS icon URL. Both tables index UTC download timestamps. Items resolve media by namespace, locale, the `item` media type, and media ID.
- Startup applies migrations through `20261212121341_AddAuctionStatisticsCaches`, which backfills houses from distinct snapshot house keys and preserves snapshot and observation rows. `UseSharedBattleNetMedia` coalesces old icon rows with a media ID, preferring the latest nonempty icon, and skips legacy rows without a verified media ID.
- `DatabaseInitializer.InitializeAsync` validates migration history and enables WAL for file-backed SQLite. Shared in-memory test databases apply the same migrations.

## 4. Services & Background Workers

- `IDbContextFactory<AppDbContext>` (singleton) creates SQLite contexts with foreign keys enabled.
- `BattleNetOAuthHandler` exchanges the authorization code and verifies guild membership with `BattleNetApi`. `BattleNetAccounts` creates and deletes local accounts and synchronizes their verified domains on sign-in and session rechecks.
- `BattleNetSessions` holds access tokens, expiry, and last successful verification time in memory. HTTP authentication and Blazor circuit guards share the 15-minute on-demand guild check. The circuit guard binds the authenticated session on the first connection and checks it on reconnect and inbound activity. Session revocation disconnects associated Blazor connections.
- The web host registers `BattleNetAuctionWorker` from `Importer`. It reads distinct saved guild domains on startup and every 30 minutes, refreshes the regional auction-house indexes when due, and appends changed commodity snapshots. It creates or reuses the auction house in the snapshot transaction. It uses one application token in memory per active cycle and writes UTC audit events with origin `Importer`.
- After commodity commits, `BattleNetAuctionWorker` deduplicates new observation IDs by regional `static-forever-{region}` namespace with locale `en_GB`. Item and media searches use double-pipe OR filters in batches of up to 50 distinct IDs and set the page size to the batch size. The worker honors shared API backoff and logs warnings for omitted items. Icon downloads use saved or newly downloaded `media.id` values with `tags=item` and cache one row per media key. Saved references allow icon retries alongside metadata downloads. Legacy items without references are eligible for a metadata lookup when a new observation includes the item.
- `AuctionImportHistory` reads structured cycles and their house attempts from SQLite.
- `DownloadedDataCleanup` runs after migrations and before the first import, then hourly. It invalidates cache rows affected by snapshot expiry and deletes due indexes, snapshots, items, media, import cycles, and audit events in one SQLite transaction. Dependent rows cascade with their indexes, snapshots, and cycles. It then deletes remaining cache rows and houses with no retained snapshots in the same transaction.
- `BattleNetAuctionWorker` rechecks stored index fallback after a failed refresh. If a conditional snapshot request returns HTTP 304 after its snapshot was purged, the worker retries without validators.
- `Core.Statistics.CommodityStatistics.CalculateSnapshots` accepts commodity snapshots, observations, region, house ID, and item ID and returns `CommoditySnapshotStatistics`. `CalculateSlots` accepts those results and `UtcSlot` bounds and returns `CommoditySlotStatistics`. Both methods are pure calculations.
- Scoped `IArbitrageAnalyticsService` exposes `GetSlotAsync(region, houseId, itemId, UtcSlot, cancellationToken)` and `GetScreenerAsync(region, houseId, itemId, UtcSlot or TimeSpan, cancellationToken)`. It populates the corresponding cache on demand. A zero lookback spans all eligible snapshots. SQLite write transactions serialize cache materialization with snapshot import and expiry.
- `IArbitrageAnalyticsService.GetItemStatsAsync(region, houseId, itemId or IReadOnlyList<int>, cancellationToken)` returns `ItemStats` with the latest eligible minimum unit price in decimal copper, total listed units, and a cached 7-day UTC screener summary. Snapshot ID breaks ties in resolved UTC time.
- Scoped `IItemLookupService.SearchAsync(region, houseId, name, classId, subclassId, cancellationToken)` returns unique `ItemLookupMatch` records for observed items with regional `en_GB` metadata. It supports literal case-insensitive name matching and class and subclass filters.
- `AuctionStatisticsInvalidation` removes affected rows in the import or expiry transaction. It matches eligible observations by house, item, and resolved snapshot time. Whole slots exclude the end boundary and screener windows include it.
- The web host registers Data Protection, static SSR with Interactive Server support, and systemd integration.

## 5. UI Pages & Routes

- `Components/Shared/WowMoney.razor` renders signed `long Copper` amounts in colored gold, silver, and copper spans with inherited tabular figures.
- `/sign-in` renders the privacy policy alongside the sign-in link and shows a retry message if Battle.net verification is unavailable. `/sign-in/battle-net` and `/oauth2redirect` handle OAuth.
- `/` (`Home.razor`, Static SSR) shows distinct item IDs from retained commodity observations, retained snapshots including empty downloads, and registered Battle.net accounts. With zero snapshots it shows a message about the first Battle.net import.
- The shared header links to `/import-history` and renders Last Import during SSR as the latest retained snapshot download time with a `UTC` suffix, or Never when there are no snapshots.
- The protected pages' shared menu bar has a Sign out button that posts to `/sign-out` with an antiforgery token.
- `/account` has antiforgery-protected POST actions at `/sign-out` and `/account/delete`. Deleting an account revokes all of its sessions.
- `/privacy` renders the privacy policy after sign-in. Both privacy policy views disclose storage of verified guild regions and rulesets.
- `/import-history` (Static SSR) shows the last 30 days of auction import cycles, newest first, with 50 cycles per page and expandable per-house results.
- `/Error` and `/not-found` (Static SSR) render error pages. `/upload` returns 404.

## 6. Key Files & Folder Map

- `WoWAHStats/Program.cs` configures the host, forwarded headers, storage, and database startup.
- `WoWAHStats/Authentication/` contains the Battle.net OAuth, account, session, and Blazor authorization code.
- `Core/Data/` contains the EF Core context, initializer, and migrations.
- `WoWAHStats/Components/Layout/MainLayout.razor` and `WoWAHStats/wwwroot/css/app.css` provide the shared dark dashboard shell.
- `AutoTest/StartupHttpTests.cs` covers the dashboard, fresh and baseline database startup, in-place cache migration, cache persistence across restart, cache migration rollback, WAL, and unsupported databases.
- `AutoTest/BattleNetAuthenticationTests.cs` covers sign-in, verified domain updates, proxy callback URLs, session expiry, account deletion, and circuit revocation using simulated Battle.net responses.
- `AutoTest/BattleNetUserTests.cs` covers duplicate keys and deletion using the per-test migrated SQLite databases from `AutoTest/Utils/TestDbContextFactory.cs`.
- `AutoTest/ImporterAuctionTests.cs` covers application credentials, index discovery and refresh, expiry and fallback, regional house selection, snapshot storage, HTTP validators, and request throttling.
- `AutoTest/ImporterAuctionCatalogTests.cs` covers commit ordering, candidate deduplication, parallel searches with saved references, exact OR filters, distinct media and item IDs, batch sizing and shared media reuse, media-type ID collisions, restart retries, throttling, and catalog expiry and observation preservation.
- `AutoTest/ImporterCleanupTests.cs` covers startup and hourly cleanup, expiry boundaries, cascades, outage recovery, and a conditional response whose snapshot expires during the request.
- `AutoTest/AuctionImportHistoryHttpTests.cs` covers access control, pagination, the 30-day window, and display of house metrics.
- `AutoTest/DashboardHttpTests.cs` covers account counts, distinct tracked items, empty snapshots, the shared Last Import timestamp, failed and unchanged requests, and retention cleanup.
- `AutoTest/CommodityStatisticsTests.cs` covers snapshot eligibility, percentile ranks, UTC assignment, slot medians, and supply aggregation.
- `AutoTest/AuctionStatisticsCacheTests.cs` covers UTC and statistics round-trips, exact-key uniqueness in each cache, and auction house foreign-key restrictions.
- `AutoTest/ArbitrageAnalyticsTests.cs` covers on-demand materialization, UTC bounds, endpoint membership, unrounded spread, import invalidation, rollback, and overlapping cache requests and imports.
- `AutoTest/ItemScreenerTests.cs` covers catalog and house filtering, single and batch item analytics, snapshot eligibility and tie-breaking, item-specific UTC lookbacks, and fractional screener cache round-trips.

## 7. Known Constraints / Pending Decisions

- Structured import history starts with the Step 1.4 migrations. Import cycles and text audit events are subject to the 30-day cleanup.
- Live guild membership verification requires a manual sign-in with the configured client registration. The backup retention policy remains open in Step 8.
