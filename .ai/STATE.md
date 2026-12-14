# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Include only schemas, signatures, routes, and config keys. Identify the completed step.

## 1. Current Status

- **Last Completed Step:** [Step 5.2](STEP5-2.md)
- **Production Deployment:** Deployed after Step 1.5 as a Linux systemd service. Nginx runs on a separate host and proxies to port `5070`. The service uses private writable temporary directories (`PrivateTmp=true`).
- **Solution / Project Name:** `WoWAHStats`
- **Build & Run Status:** .NET 10 Release test run passed all 134 tests, including three Playwright browser tests in Edge.

## 2. Configuration

- `LiquidityDepth:MaxLevels` defaults to 25 and is validated as a positive integer at startup.
- `IntradayChart:MaxPriceBands` defaults to 25 and is validated as a positive integer at startup.

- `Storage:DataDirectory` uses `./data` relative to the app content root in development and `/var/lib/wowahstats` in production. Holds `wowahstats.db` and Data Protection keys in `keys/`.
- `ClientID` and `ClientSecret` in the web app's .NET User Secrets select the OAuth registration shared by sign-in and the importer. A complete `BattleNet:ClientId` and `BattleNet:ClientSecret` pair takes precedence when configured.
- `BattleNet:AllowedGuilds` matches character IDs from the regional WoW: Forever account profile to guild rosters. The default is EU ruleset `15`, guild `moonglade-tea-co`.
- `BattleNet:CommodityPollingInterval` sets the commodity import cadence as a `TimeSpan` read at startup. It defaults to `00:30:00` and is validated against the timer's supported range.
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
- `ItemTimeSlotStatCache` and `ScreenerSlotStatCache` each use a `long` primary key and a unique index on `(Region, HouseId, ItemId, StartUtc, EndUtc)`. Both bounds round-trip as UTC `DateTime` values. The item cache stores whole-copper minimum, P5, P25, and median prices, snapshot count, and average listed units. The screener cache stores whole-copper hourly P5 extrema, nullable decimal spread percentage, and nullable whole-copper `MedianHourlyP5Copper`. Migration `20261214160642_AddMedianHourlyP5` adds the column in place.
- `AuctionImportCycles` stores cycle start, finish, and status. `AuctionHouseImports` stores each attempt's domain, house, status, HTTP code, listing and observation counts, downloaded bytes, and elapsed milliseconds. Deleting a cycle cascades to its attempts.
- `BattleNetItems` uses `(Namespace, Locale, ItemId)` and stores name, class and subclass IDs, quality, base item level, and optional media ID. `BattleNetMedia` uses `(Namespace, Locale, MediaType, MediaId)` and stores a nullable HTTPS icon URL. Both tables index UTC download timestamps. Items resolve media by namespace, locale, the `item` media type, and media ID.
- `BattleNetItemClasses` stores a name, indexed UTC download time, and subclass completion flag per `(Namespace, Locale, ClassId)`. `BattleNetItemSubclasses` adds `SubclassId` to that key and stores the label. Deleting a class cascades to its subclasses. Items and observations are independent of these tables.
- Migration `20261214154759_RemoveInvalidCraftingRecipes` removes invalid definitions and cascades to their item rows while preserving tier memberships. `BattleNetProfessionIndexes`, `BattleNetProfessions`, `BattleNetSkillTiers`, and `BattleNetRecipes` are scoped by namespace and locale with UTC download times and nullable last-modified validators. The index stores discovered IDs. Professions own discovered tier names. Tier listings own recipe memberships independent of definitions. Definitions own ordered ingredient and output rows with item IDs and decimal fixed quantities or bounds. `BattleNetCraftingRetries` stores pending request paths and retry timing in the same scope.
- Migration `20261214173300_RemoveRecipesWithUnknownItems` removes definitions and their item rows when any referenced item lacks a matching `BattleNetItems` entry in the recipe's namespace and locale. Tier memberships remain available for rediscovery.
- `DatabaseInitializer.InitializeAsync` validates migration history and enables WAL for file-backed SQLite. Shared in-memory test databases apply the same migrations.

## 4. Services & Background Workers

- `IDbContextFactory<AppDbContext>` (singleton) creates SQLite contexts with foreign keys enabled.
- `BattleNetOAuthHandler` exchanges the authorization code and verifies guild membership with `BattleNetApi`. `BattleNetAccounts` creates and deletes local accounts and synchronizes their verified domains on sign-in and session rechecks.
- `BattleNetSessions` holds access tokens, expiry, and last successful verification time in memory. HTTP authentication and Blazor circuit guards share the 15-minute on-demand guild check. The circuit guard binds the authenticated session on the first connection and checks it on reconnect and inbound activity. Session revocation disconnects associated Blazor connections.
- The web host registers `BattleNetAuctionWorker` from `Importer`. It reads distinct saved guild domains on startup and at the configured polling interval, refreshes the regional auction-house indexes when due, and appends changed commodity snapshots. HTTP 429 responses without `Retry-After` use a 30-minute backoff. The worker creates or reuses the auction house in the snapshot transaction, holds one application token in memory per active cycle, and writes UTC audit events with origin `Importer`.
- After commodity commits, `BattleNetAuctionWorker` deduplicates new observation IDs by regional `static-forever-{region}` namespace with locale `en_GB`. Item and media searches use double-pipe OR filters in batches of up to 50 distinct IDs and set the page size to the batch size. The worker honors shared API backoff and logs warnings for omitted items. Icon downloads use saved or newly downloaded `media.id` values with `tags=item` and cache one row per media key. Saved references allow icon retries alongside metadata downloads. Legacy items without references are eligible for a metadata lookup when a new observation includes the item.
- After regional catalog enrichment, the worker caches the Battle.net item class index and downloads missing subclass lists from class details. Subsequent enrichment retries incomplete lists. Hourly cleanup expires classes and their subclasses with the 30-day index retention period.
- `BattleNetAuctionWorker` checks the crafting catalog in `static-forever-eu` with `en_GB` on startup and weekly, and retries outstanding requests on eligible importer cycles. It imports every listed profession skill tier by ID and removes tier memberships when Battle.net drops a tier ID. Crafting requests use the same credentials and backoff as auctions, with a combined limit of 10 starts per second and 10 requests in flight. Crafting discovery and recipe definitions expire after 30 days. Recipe membership and item rows expire with their parent downloads.
- The crafting importer requires at least one ingredient and one output, with positive fixed quantities or range bounds and matching item metadata for every row. It removes invalid recipe definitions, retains the tier membership, and retries at the next weekly check.
- `AuctionImportHistory` reads structured cycles and their house attempts from SQLite.
- `DownloadedDataCleanup` runs after migrations and before the first import, then hourly. It invalidates cache rows affected by snapshot expiry and deletes due indexes, snapshots, items, media, import cycles, and audit events in one SQLite transaction. Dependent rows cascade with their indexes, snapshots, and cycles. It then deletes remaining cache rows and houses with no retained snapshots in the same transaction.
- The cleanup transaction removes recipe definitions whose referenced item metadata expires, retaining their tier memberships.
- `BattleNetAuctionWorker` rechecks stored index fallback after a failed refresh. If a conditional snapshot request returns HTTP 304 after its snapshot was purged, the worker retries without validators.
- `Core.Statistics.CommodityStatistics.CalculateSnapshots` accepts commodity snapshots, observations, region, house ID, and item ID and returns `CommoditySnapshotStatistics`. `CalculateSlots` accepts those results and `UtcSlot` bounds and returns `CommoditySlotStatistics`. Both methods are pure calculations.
- Scoped `IArbitrageAnalyticsService` exposes `GetSlotAsync(region, houseId, itemId, UtcSlot, cancellationToken)` and `GetScreenerAsync(region, houseId, itemId, UtcSlot or TimeSpan, cancellationToken)`. It populates the corresponding cache on demand. A zero lookback spans all eligible snapshots. SQLite write transactions serialize cache materialization with snapshot import and expiry.
- `IArbitrageAnalyticsService.GetItemStatsAsync(region, houseId, itemId or IReadOnlyList<int>, cancellationToken)` returns `ItemStats` with the latest eligible minimum unit price in decimal copper, total listed units, and a cached 7-day UTC screener summary. Snapshot ID breaks ties in resolved UTC time.
- `IArbitrageAnalyticsService.GetRepresentativePricesAsync(region, houseId, itemIds, cancellationToken)` returns available whole-copper median prices keyed by distinct item ID. It uses each item's inclusive 7-day screener window and the same hourly P5 series. New screener rows include the median. Tier pricing backfills the median on existing rows in the cache transaction.
- `IArbitrageAnalyticsService.GetHistoryAsync(region, houseId, itemId, nowUtc, cancellationToken)` returns retained house time bounds, latest eligible item time and 72-hour freshness. `GetSlotsAsync(region, houseId, itemId, slots, cancellationToken)` returns a nullable summary per UTC interval. Single and batch requests share one cache path with parameterized multi-row inserts.
- Scoped `IItemLookupService.SearchAsync(region, houseId, name, classId, subclassId, cancellationToken)` returns one `ItemLookupMatch` per observed item with regional `en_GB` metadata. Matches include quality, base item level, optional class and subclass names, and an optional icon URL. The service supports literal case-insensitive name matching and class and subclass filters.
- `IArbitrageAnalyticsService.GetLiquidityDepthAsync(region, houseId, itemId, cancellationToken)` uses the latest eligible snapshot. `CommodityStatistics.CalculateLiquidityDepth` returns ascending price levels or brackets bounded by that scan's quantity-weighted P5 and P95, with original price bounds, units, cumulative units, cost and supply percentage.
- Scoped `IntradayChartData.LoadAsync(house, itemId, window, zone, mode, cancellationToken)` reads market scans and the selected item's eligible observations in one SQLite query. It returns 24 hourly summaries per displayed day group with P5, median, average units by shared price band, and folded end-band averages. The lowest hourly P5 and highest hourly P95 across the displayed day groups set the shared band range. The full observed range applies if the bounds coincide. The y-axis matches the band range or spans one copper on either side of a single observed price.
- Scoped `AuctionBrowser` lists snapshot houses and joins lookup matches to batch statistics by ID. `GetItemAsync` returns `ItemDetails` with the regional item, category labels, optional icon URL, house choices, selected market statistics, and liquidity depth. `ItemCatalog` shares the catalog projection for lookup and details.
- Scoped `CraftingExplorer.GetMarketAsync(house, token)` returns profession branches whose recipes have regional item metadata and eligible observations for every ingredient and output in the selected house. `GetEstimatesAsync(house, tier, token)` uses one distinct item-price batch and returns estimates only for recipes with complete metadata and price coverage.
- `AuctionStatisticsInvalidation` removes affected rows in the import or expiry transaction. It matches eligible observations by house, item, and resolved snapshot time. Whole slots exclude the end boundary and screener windows include it.
- The web host registers Data Protection, static SSR with Interactive Server support, and systemd integration.

## 5. UI Pages & Routes

- `Components/Shared/WowMoney.razor` renders signed `long Copper` amounts in colored gold, silver, and copper spans with inherited tabular figures.
- `Components/Shared/WowItemBadge.razor` accepts `ItemId`, `Name`, `Quality`, `IconUrl`, `Size`, and `Href`. It displays a quality-colored name and an icon border based on the shared form-field border with a subtle quality tint. `wwwroot/js/itemBadge.js` hides failed images, leaving the same square as an unavailable icon.
- `/sign-in` renders the privacy policy alongside the sign-in link and shows a retry message if Battle.net verification is unavailable. `/sign-in/battle-net` and `/oauth2redirect` handle OAuth.
- `/` (`Home.razor`, Static SSR) shows distinct item IDs from retained commodity observations across all auction houses, distinct recipe IDs from retained recipe definitions, retained snapshots including empty downloads, and registered Battle.net accounts. With zero snapshots it shows a message about the first Battle.net import.
- With snapshots, `/` renders Interactive Server `ItemScreener` with Alliance preferred, optional `q`, `region`, and `houseId` query parameters, 300 ms name search delay, spread and supply sorting, and small linked item badges with class and subclass labels. Blank searches skip lookup and analytics.
- `/crafting` is protected and linked from the main navigation. Interactive Server `CraftingMarketTree` uses the screener's auction-house ordering and `region` and `houseId` query parameters. Opening a skill tier loads 7-day median of hourly P5 estimates with retry and faction results. It renders recipes only after confirming complete coverage. Recipe details show catalog quantities and market-scoped item links. Market changes reset the tree and cancel pending tier loads.
- `/item/{ItemId:int}` (Interactive Server) accepts `region` and `houseId` and offers a house choice for ambiguous links. It displays a large item badge, base item level and ID, regional labels with numeric fallbacks, a Wowhead link, and available market statistics. The badge follows the selected house's region or the first available house's region before selection. Missing matching metadata or observations returns 404.
- The item header displays the browser timezone from `wwwroot/js/timeZone.js` or a labeled UTC fallback. `ItemIntervals` shows freshness warnings, a local date range, a `7d` or `30d` lookback, and the day controls above liquidity depth. `BattleNetSessions` holds both selections per sign-in, initially 30 days and all days.
- `LocalWindow.GetGroupsAsync` groups dated intervals and nullable summaries by local hour and day group, including separate UTC intervals for repeated hours. Windows use the latest eligible item time or the last house scan.
- `ItemIntervals` uses `LocalWindow.Slots` to render the intraday heatmap and smoothed price curves on the item page. The comparison plots share the price axis and supply scale. `BattleNetSessions` holds the comparison layout and Reading the chart preference per sign-in.
- The selected item market shows liquidity depth with unit price ranges, per-level supply bars, cumulative units and buyout cost, or an empty state when no listings qualify.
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
- `AutoTest/StartupHttpTests.cs` covers the dashboard, fresh and baseline database startup, in-place cache migration, invalid recipe removal on upgrade, cache persistence across restart, cache migration rollback, WAL, and unsupported databases.
- `AutoTest/BattleNetAuthenticationTests.cs` covers sign-in, verified domain updates, proxy callback URLs, session expiry, account deletion, and circuit revocation using simulated Battle.net responses.
- `AutoTest/BattleNetUserTests.cs` covers duplicate keys and deletion using the per-test migrated SQLite databases from `AutoTest/Utils/TestDbContextFactory.cs`.
- `AutoTest/ImporterAuctionTests.cs` covers application credentials, polling cadence and interval validation, index discovery and refresh, expiry and fallback, regional house selection, snapshot storage, HTTP validators, and request throttling.
- `AutoTest/ImporterAuctionCatalogTests.cs` covers commit ordering, candidate deduplication, parallel searches with saved references, exact OR filters, distinct media and item IDs, batch sizing and shared media reuse, media-type ID collisions, restart retries, throttling, and catalog expiry and observation preservation.
- `AutoTest/ImporterCraftingTests.cs` covers import of all listed tiers, recipe membership, quantity storage and validation, request limits and backoff, restart and weekly checks, conditional requests, expiry, and authoritative removals.
- `AutoTest/ImporterCleanupTests.cs` covers startup and hourly cleanup, expiry boundaries, cascades, outage recovery, and a conditional response whose snapshot expires during the request.
- `AutoTest/AuctionImportHistoryHttpTests.cs` covers access control, pagination, the 30-day window, and display of house metrics.
- `AutoTest/DashboardHttpTests.cs` covers dashboard counts, Last Import, catalog changes and expiry, house and region filtering, item media scoping and badge fallbacks, spread badges, unavailable statistics, item links, direct house selection, and 404s. Catalog and cleanup tests also cover class detail retries, label scoping, cache reuse, and cascading expiry.
- `AutoTest/CommodityStatisticsTests.cs` covers snapshot eligibility, percentile ranks, UTC assignment, slot medians, and supply aggregation.
- `AutoTest/AuctionStatisticsCacheTests.cs` covers UTC and statistics round-trips, exact-key uniqueness in each cache, and auction house foreign-key restrictions.
- `AutoTest/ArbitrageAnalyticsTests.cs` covers on-demand materialization, UTC bounds, endpoint membership, unrounded spread, import invalidation, rollback, and overlapping cache requests and imports.
- `AutoTest/LiquidityDepthTests.cs` covers snapshot selection, weighted brackets and fallback ranges, cost and supply totals, configuration validation, and item page rendering.
- `AutoTest/ItemScreenerTests.cs` covers catalog and house filtering, single and batch item analytics, snapshot eligibility and tie-breaking, item-specific UTC lookbacks, and fractional screener cache round-trips.
- `AutoTest/CraftingExplorerTests.cs` covers protected navigation, market filtering, tier pricing, gain and loss arithmetic, ranges and factions, nullable median migration and backfill, and import invalidation. Its Playwright test runs `crafting.cjs` to cover tier and recipe expansion, item links, retry, and cancellation on market changes.

- `AutoTest/LocalIntervalTests.cs` and `IntervalAnalyticsTests.cs` cover clock transitions, day groups, cache batching, history bounds, freshness and session isolation. `IntradayChartTests.cs` covers scan denominators, pooled percentiles, bracket bounds, folded supply, the shared scale, curve gaps and midnight continuity. `IntervalBrowserTests.cs` runs `intervals.cjs` and `itemBadges.cjs` when `WOWAHSTATS_BROWSER_NODE` points to Node with Playwright available. These cover chart interaction and session preferences, and the empty badge square after a failed image request. `WOWAHSTATS_BROWSER_CHANNEL=msedge` selects Edge.

## 7. Known Constraints / Pending Decisions

- Structured import history starts with the Step 1.4 migrations. Import cycles and text audit events are subject to the 30-day cleanup.
- Live guild membership verification requires a manual sign-in with the configured client registration. The backup retention policy remains open in Step 8.
