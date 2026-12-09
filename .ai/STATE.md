# Project State

## 1. Current Status

- Completed [Step 1](STEP1.md) for the `AuctioneerStats` solution.
- Completed [Step 2.1](STEP2-1.md) with the SQLite schema, migration, and database tests.
- Implemented the WoW Forever Lua parser described in [Step 2.2](STEP2-2.md).
- Completed [Step 2.3](STEP2-3.md) with the scan import service and SQLite integration tests.
- Implemented [Step 2.4](STEP2-4.md) with batch uploads on the dashboard and the upload history page.
- Completed [Step 2.5](STEP2-5.md) with database-backed dashboard KPIs and the latest scan badge.
- Completed [Step 2.6](STEP2-6.md) with scoped parser and import service registrations and verification of the startup `CreateAuctionSchema` migration.
- Completed [Step 3.1](STEP3-1.md) with pure snapshot and UTC slot statistics.
- Completed [Step 3.2](STEP3-2.md) with separate SQLite caches for whole-slot statistics and screener summaries, plus startup verification.
- Completed [Step 3.3](STEP3-3.md) with on-demand UTC cache materialization and transactional invalidation on import.
- Completed [Step 3.4](STEP3-4.md) with faction-scoped item lookup and single-item and batch screener statistics.
- Completed [Step 3.5](STEP3-5.md) with the shared `WowMoney` component and dark-theme currency styles.
- Completed [Step 3.6](STEP3-6.md) with manual WoW item catalog imports, HTTP revalidation, auction links, and catalog-backed item lookup.
- Implemented [Step 3.7](STEP3-7.md) with a faction-aware dashboard screener, catalog-backed filters, per-item analytics route, and per-file upload history refresh.
- Completed [Step 3.8](STEP3-8.md) with item liquidity depth from the latest eligible faction snapshot. Automated coverage includes the rendered item route and its bar widths. Browser verification confirmed that the liquidity bars sit beside their unit counts and share a common scale.
- Implemented [Step 3.9](STEP3-9.md) with browser-local auction history controls, dated hourly groups, and a 72-hour item freshness warning. Automated tests cover the interval calculations, cache, and rendered defaults and warnings. Interactive browser verification remains pending.
- The .NET 10 solution builds and the app starts in Development.
- Routed pages use static server rendering by default. The dashboard, upload page, shared scan uploader, and latest scan badge use Interactive Server rendering.

## 2. Configuration

- `Storage:DataDirectory` defaults to `/var/lib/auctionstats` in Production and `./data` in Development. Relative paths resolve from the app's content root.
- `LiquidityDepth:MaxLevels` defaults to 25 in `appsettings.json`. It must be a positive integer and controls both the distinct-price threshold and the number of brackets used above that threshold. Changes take effect after restart.
- `ItemDatabase:ImportPath` enables the private catalog import page. Both base and Development app settings supply the same path. `ItemDatabase__ImportPath` can override it at deployment with an operator-only path. Share the HTTPS URL directly with operators and exclude it from any reverse-proxy access logs.
- `Logging:LogLevel:Default` is `Information` and `Logging:LogLevel:Microsoft.AspNetCore` is `Warning`.
- `AllowedHosts` is `*`.

## 3. Database

- `AppDbContext` exposes `Factions`, `ImportedFiles`, `AuctionEntries`, `ItemTimeSlotStatCaches`, and `ScreenerSlotStatCaches`. `CreateAuctionSchema` creates the first three tables after `InitialBaseline`. `AddItemTimeSlotStatCache` creates the original combined cache table, and `SplitScreenerSlotStatCache` gives each cache its own table.
- `AddItemDatabase` adds the `ItemData` and `ImportedItemDatabases` DbSets and tables. `ItemData` stores the supplied `ItemId` as its primary key with `Name`, `Class`, and `SubClass`. The importer maintains one `ImportedItemDatabase` row keyed by its SHA-256 fingerprint, with a nullable ETag, a UTC timestamp, and the saved item count.
- `Factions.Name` is unique and limited to `_Alliance`, `_Neutral`, and `_Horde`.
- `ImportedFile.Succeeded` records the outcome of an import attempt. The uppercase hexadecimal SHA-256 hash is unique among successful imports. Failed attempts can share the hash of the bytes received and omit it when an interruption occurred before any bytes were read. The file version and scan timestamps can be null when unavailable.
- `AuctionEntry` references a faction and an imported file. It stores the scan's required `ItemId` and the numeric WoW class and subclass IDs in `ItemType` and `ItemSubType`. Its optional `ItemDataId` links to the current catalog and uses `ON DELETE SET NULL`. Imported entries store the buyout value in both `Price` and `BuyoutPrice`.
- `AuctionEntries` indexes cover `ImportedFileId`, `ItemType`, `Price`, `Quantity`, `ScannedTimestamp`, `LastScannedTimestamp`, and the composite `(FactionId, ItemId, LastScannedTimestamp)`.
- Imported file and auction timestamps are stored as UTC. EF Core restores `DateTimeKind.Utc` when reading them from SQLite.
- Both cache tables reference `Faction` and enforce one row per faction, item, and exact pair of UTC bounds, with the shared UTC converter on both bounds. `ItemTimeSlotStatCache` stores required whole-slot prices in integer copper, snapshot count, and average listed units. `ScreenerSlotStatCache` stores required hourly P5 extrema in integer copper and a nullable decimal spread percentage.
- On startup, a pending migration replaces `{DataDirectory}/auctionstats.db` and applies the schema to the fresh database. Startup preserves the database when all migrations are applied. SQLite uses WAL mode and enforces foreign keys.

## 4. Services and Hosting

- `IDbContextFactory<AppDbContext>` (singleton) creates SQLite contexts.
- `IAuctioneerParser` resolves to `AuctioneerParser` (scoped). The parser requires numeric `AucScanData["Version"]` equal to `1.4` before reading faction ropes. It reports unsupported versions through `UnsupportedScanVersionException.DetectedVersion` and returns the validated version with the records in `ParsedScan`. It requires 27 tuple positions, ignores the value at position 15, returns UTC scan timestamps, and extracts `BuyoutPrice` from position 17.
- `IScanImportService` resolves to `ScanImportService` (scoped), which uses `IAuctioneerParser`. It hashes upload bytes as they arrive, checks successful imports for duplicates, and saves new auctions with parameterized multi-row SQLite inserts within one transaction. It silently drops zero-buyout records and returns separate `RecordsImported` and `RecordsDropped` counts. Only imported entries contribute to the persisted count, and all parsed records contribute to scan timestamps. On failure it records a separate attempt with the received byte count and hash when available, then propagates the original exception.
- The import service optionally reports bytes uploaded, the parsing stage, and records saved after each group of up to 2,000. Successful results include the factions with saved entries and the latest scan timestamp.
- Within the import transaction, `ScanImportService` deletes cached statistics for each faction and item with an eligible snapshot inside the cached interval. Whole-slot intervals exclude their end and screener lookbacks include it. Earlier entries remain available as long as their observation sets are unchanged.
- `AuctionStatisticsCalculator` computes minimum, P5, P25, median, and total listed units from eligible listings for a selected faction and item. It builds one snapshot per imported file using `AuctionEntry.LastScannedTimestamp`, the copy of `ImportedFile.LatestScannedAt`. For each nonempty UTC slot it returns the median of each snapshot price metric, the snapshot count, and average supply. Slots include the start and exclude the end. Distinct imports at the same scan time count separately.
- `ItemDatabaseImportService` (singleton) serializes manual downloads and sends the current ETag when available. A `304` leaves both tables untouched. A `200` with identical bytes and a different ETag replaces only the import record. Other `200` responses validate and replace the catalog and metadata and reattach matching auctions in a single transaction. The importer rejects duplicate IDs, missing headers, and catalogs with no valid rows. It skips other invalid rows and logs accepted blank categories at error level.
- `SqliteBatchInsert` writes auction and catalog rows with prepared multi-row statements of up to 32 rows each. It reuses the SQL statement and its parameters within the existing write transaction. Scan timestamps use the same UTC normalization as EF Core.
- Full catalog imports log elapsed times for download, validation, opening the transaction, deleting old rows, inserting new rows, and relinking auctions.
- `ScanImportService` links each newly saved auction whose ID exists in `ItemData` within the scan write transaction.
- `IItemLookupService` resolves to `ItemLookupService` (scoped). It filters the current catalog by case-insensitive literal name substring and exact class and subclass labels, including catalog items without auctions. A subclass requires its parent class. Each result carries the catalog labels and a Wowhead URL generated from its item ID. The selected faction is used when requesting auction statistics.
- `IArbitrageAnalyticsService` resolves to `ArbitrageAnalyticsService` (scoped). It materializes whole-slot statistics and screener summaries in their separate caches on request. It accepts exact UTC bounds and resolves screener durations from the selected item's eligible snapshots, including aligned 24-hour, 7-day, and 30-day windows and all-time bounds. The screener groups included snapshots by UTC clock hour and calculates spread from unrounded hourly P5 values. Empty results create no rows. SQLite write transactions serialize materialization with imports.
- The single-item and batch `GetItemStatsAsync` overloads return the latest eligible snapshot's decimal minimum unit price and total available units with the cached 7-day UTC screener summary. A newer scan without eligible listings for the item leaves its last observed price and supply available. The highest `ImportedFileId` breaks ties for the current snapshot. The batch reads snapshots and materializes missing summaries in one SQLite transaction and sends each item ID list as a single parameter to stay within SQLite's variable limit.
- `GetLiquidityDepthAsync` reads the most recent eligible snapshot for the faction and item, using the highest `ImportedFileId` to break UTC scan-time ties. It groups by decimal unit price up to the configured depth limit, then uses that many equal-width brackets with bounds just inside the quantity-weighted P5 and P95. It folds outliers into the end brackets, falls back to the full price range when the bounds are unusable, and sums original stack buyouts for cumulative cost.
- `GetItemSnapshotHistoryAsync` returns the earliest and latest eligible snapshot times in UTC and checks the inclusive 72-hour window ending at the supplied current time. The batched `GetSlotStatisticsAsync` overload reuses exact UTC cache keys and materializes missing nonempty summaries together in one SQLite transaction. The app registers `TimeProvider.System` for the item page clock.
- The scoped `ScanUploadUpdates` service notifies the dashboard and shared header after each file finishes. The upload history still refreshes after the batch.
- Data Protection stores its keys in `{DataDirectory}/keys`.
- The host integrates with systemd and processes `X-Forwarded-For` and `X-Forwarded-Proto` from trusted proxies.

## 5. UI Routes

- `/` (`Home.razor`) keeps the shared scan uploader visible and displays the distinct tracked item count, the count of all import attempts recorded in `ImportedFiles`, and the factions represented in saved auction entries.
- The dashboard screener starts on Alliance, offers saved-auction factions, searches catalog items by partial name, batches faction-specific analytics, retains catalog-only rows, and sorts by spread or supply. Item links carry their faction.
- Dashboard controls apply changes live after Blazor connects, with a short delay while typing and feedback while results load. With a blank or whitespace-only name search, the screener prompts for an item name and skips catalog lookup and statistics.
- `/item/{ItemId:int}` (`ItemAnalytics.razor`) resolves current catalog items, selects an available faction when appropriate, and shows catalog details and a Wowhead link even without matching auction data.
- The item route shows liquidity depth as a price-ordered table with original unit price ranges for occupied brackets, cumulative units, and cumulative buyout cost. The Units column shows each level's unit count and a horizontal bar proportional to its share of total listed units. Unit prices are rounded to whole copper at display. The panel shows an empty state when the selected faction and item have no eligible snapshot.
- The item route shows a badge labeled “Timezone” with the browser's timezone or a UTC fallback. It offers 7d, 30d, and All lookbacks and four local day modes, and defaults to 30d and All Days. The current item and faction's latest eligible snapshot anchors the dated windows. Freshness is independent of the history controls. Each local hour group retains its dated UTC intervals, including repeated or partial hours and slots without a summary, for Step 3.10.
- The shared header displays the maximum `AuctionEntries.ScannedTimestamp` in the browser timezone, with a labeled UTC fallback and `Never` for an empty database.
- `/upload` (`Upload.razor`) shows the same uploader and refreshes the ten most recent import attempts after each completed file and batch. History includes success/failure outcome.
- The configured private catalog import path shows a `noindex` confirmation page on GET. Submitting the form removes the import button and shows an indeterminate progress bar with the shared scan-import styling. The page blocks repeat submissions while the antiforgery-protected POST runs and displays its outcome when it finishes. The path is matched by middleware and omitted from the endpoint catalog and navigation.
- The shared uploader processes dropped or selected `.lua` files sequentially, enforces a 100 MiB per-file limit, shows progress for the active file, and retains outcomes across batches for the current page visit. Upload timestamps use the browser timezone with a labeled UTC fallback.
- The shared `WowMoney` component displays signed `long` copper amounts as gold, silver, and copper with denomination colors and tabular figures. It omits zero denominations, uses unpadded digits, and displays zero as `0c`.
- `/Error` (`Error.razor`) handles production exceptions.
- `/not-found` (`NotFound.razor`) supplies the fallback UI.

## 6. Key Files

- `AuctioneerStats/Program.cs` configures hosting, services, middleware, and database initialization.
- `AuctioneerStats/Data/Migrations/` contains `InitialBaseline`, `CreateAuctionSchema`, `AddItemTimeSlotStatCache`, `SplitScreenerSlotStatCache`, `AddItemDatabase`, and the model snapshot.
- `AuctioneerStats/Data/DatabaseInitializer.cs` applies the startup database replacement policy.
- `AutoTest/EntityTests.cs` covers migrated in-memory SQLite constraints, failed import retries, successful empty imports, queries, UTC timestamps, and bulk insertion. Cache tests cover each table's unique composite key and faction foreign key, different UTC durations, fractional and null spreads, and independent results with identical keys. Catalog tests verify both new primary keys and the UTC timestamp conversion.
- `AutoTest/DatabaseInitializationTests.cs` checks database replacement for the baseline, retired migration chains, original cache migration, and the pre-catalog schema. It verifies that startup with pending migrations clears the old scans and that the new catalog, import metadata, and caches survive subsequent restarts.
- `AutoTest/AuctioneerParserTests.cs` covers the parser with fixtures from `AutoTest/TestData/` and checks version metadata, unsupported versions, and missing or malformed version fields.
- `AutoTest/ScanImportServiceTests.cs` covers successful and duplicate imports, progress reporting, returned factions and scan timestamps, zero-buyout filtering and counts, retries after malformed, unsupported, and interrupted uploads, cancellation, and rollback after a batch insertion failure.
- `AutoTest/AuctionStatisticsCalculatorTests.cs` covers quantity-weighted percentiles, decimal prices, listing eligibility, per-import snapshots, distinct imports at the same scan time, interval boundaries, average supply, and odd and even slot medians.
- `AutoTest/ArbitrageAnalyticsServiceTests.cs` verifies lookback alignment and inclusive membership, lazy materialization, whole-copper results and unrounded spread, invalidation and retention, rollback after a purge failure, and concurrent cache misses during an import through the registered services and migrated SQLite. It also verifies single-item and batch agreement, catalog-sized batches, faction filtering, latest eligible snapshot selection, same-time imports, and fractional values on a screener cache hit.
- `AutoTest/ItemLookupServiceTests.cs` verifies catalog lookup before the first scan, class and subclass filters, literal Unicode case-insensitive names, and Wowhead URLs.
- `AutoTest/ItemDatabaseImportTests.cs` uses the checked-in CSV sample and mock HTTP responses to verify field mapping, multi-batch inserts, validation, rollback, conditional requests, serialized revalidation, and private activation with antiforgery. It verifies that catalog replacement relinks auctions and removes obsolete items from lookup.
- `AutoTest/AuctionPageHttpTests.cs` starts the app with `WebApplicationFactory`, migrated SQLite in memory, and an in-memory Data Protection key repository. It verifies the server-rendered dashboard and upload page with an empty database and after importing synthetic Lua streams through the registered import service. It also verifies name search before the first scan, blank searches, faction selection, and both sort orders through dashboard query parameters.
- `AutoTest/WowMoneyTests.cs` renders the Blazor component and checks zero, negative amounts, denomination transitions, both `long` endpoints, and the CSS classes on the amount and denomination spans.
- Step 3.8 tests cover snapshot and faction selection, the default 25-price threshold, weighted percentile bounds and fallback, fractional prices, cumulative buyouts, and item-route rows, bar widths, empty states, and a one-level configuration override. `WowMoney` also has a rendering test for a cumulative total above `long.MaxValue`.
- `AutoTest/LocalAuctionHistoryTests.cs` covers local date shifts, fractional offsets and daylight saving transitions, dated lookbacks, and all day modes. Service and HTTP tests cover shared UTC boundaries, cache coexistence and reuse, the latest eligible scan anchor, and the freshness cutoff, including future scans.
- `AuctioneerStats/Components/Layout/MainLayout.razor` provides the shared dashboard shell.
- `AuctioneerStats/wwwroot/css/app.css` defines the dark theme and dashboard styles, including separate color tokens for gold (`#ffd700`), silver (`#cbd5e1`), and copper (`#c05000`).
