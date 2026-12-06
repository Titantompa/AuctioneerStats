# Project State

## 1. Current Status

- Completed [Step 1](STEP1.md) for the `AuctioneerStats` solution.
- Completed [Step 2.1](STEP2-1.md) with the SQLite schema, migration, and database tests.
- Implemented the WoW Forever Lua parser described in [Step 2.2](STEP2-2.md).
- Completed [Step 2.3](STEP2-3.md) with the scan import service and SQLite integration tests.
- The .NET 10 solution builds and the app starts in Development.
- Routed pages use static server rendering. The host supports Interactive Server components.

## 2. Configuration

- `Storage:DataDirectory` defaults to `/var/lib/auctionstats` in Production and `./data` in Development. Relative paths resolve from the app's content root.
- `Logging:LogLevel:Default` is `Information` and `Logging:LogLevel:Microsoft.AspNetCore` is `Warning`.
- `AllowedHosts` is `*`.

## 3. Database

- `AppDbContext` exposes `Factions`, `ImportedFiles`, and `AuctionEntries`. The consolidated `CreateAuctionSchema` migration creates all three tables after `InitialBaseline`.
- `Factions.Name` is unique and limited to `_Alliance`, `_Neutral`, and `_Horde`.
- `ImportedFile.Succeeded` records the outcome of an import attempt. The uppercase hexadecimal SHA-256 hash is unique among successful imports. Failed attempts can share the hash of the bytes received and omit it when an interruption occurred before any bytes were read. The file version and scan timestamps can be null when unavailable.
- `AuctionEntry` references a faction and an imported file. It stores the numeric WoW class and subclass IDs in `ItemType` and `ItemSubType`. Imported entries store the buyout value in both `Price` and `BuyoutPrice`.
- `AuctionEntries` indexes cover `ImportedFileId`, `ItemType`, `Price`, `Quantity`, `ScannedTimestamp`, `LastScannedTimestamp`, and the composite `(FactionId, ItemId, LastScannedTimestamp)`.
- Imported file and auction timestamps are stored as UTC. EF Core restores `DateTimeKind.Utc` when reading them from SQLite.
- On startup, a pending migration replaces `{DataDirectory}/auctionstats.db` and applies the schema to the fresh database. Startup preserves the database when all migrations are applied. SQLite uses WAL mode and enforces foreign keys.

## 4. Services and Hosting

- `IDbContextFactory<AppDbContext>` (singleton) creates SQLite contexts.
- `AuctioneerParser` (scoped) requires numeric `AucScanData["Version"]` equal to `1.4` before reading faction ropes. It reports unsupported versions through `UnsupportedScanVersionException.DetectedVersion` and returns the validated version with the records in `ParsedScan`. It requires 27 tuple positions, ignores the value at position 15, returns UTC scan timestamps, and extracts `BuyoutPrice` from position 17.
- `IScanImportService` resolves to `ScanImportService` (scoped). It hashes upload bytes as they arrive, checks successful imports for duplicates, and saves new auctions in batches of 2,000 within a transaction. It silently drops zero-buyout records and returns separate `RecordsImported` and `RecordsDropped` counts. Only imported entries contribute to the persisted count, and all parsed records contribute to scan timestamps. On failure it records a separate attempt with the received byte count and hash when available, then propagates the original exception.
- Data Protection stores its keys in `{DataDirectory}/keys`.
- The host integrates with systemd and processes `X-Forwarded-For` and `X-Forwarded-Proto` from trusted proxies.

## 5. UI Routes

- `/` (`Home.razor`) shows three placeholder metrics and a link to upload the first scan.
- `/Error` (`Error.razor`) handles production exceptions.
- `/not-found` (`NotFound.razor`) supplies the fallback UI. Requests to `/upload` return HTTP 404.

## 6. Key Files

- `AuctioneerStats/Program.cs` configures hosting, services, middleware, and database initialization.
- `AuctioneerStats/Data/Migrations/` contains `InitialBaseline`, `CreateAuctionSchema`, and the model snapshot.
- `AuctioneerStats/Data/DatabaseInitializer.cs` applies the startup database replacement policy.
- `AutoTest/EntityTests.cs` covers migrated in-memory SQLite constraints, failed import retries, successful empty imports, queries, UTC timestamps, and bulk insertion.
- `AutoTest/DatabaseInitializationTests.cs` checks database replacement for the baseline and retired migration chains and checks subsequent startup against a temporary SQLite file.
- `AutoTest/AuctioneerParserTests.cs` covers the parser with fixtures from `AutoTest/TestData/` and checks version metadata, unsupported versions, and missing or malformed version fields.
- `AutoTest/ScanImportServiceTests.cs` covers successful and duplicate imports, zero-buyout filtering and counts, retries after malformed, unsupported, and interrupted uploads, cancellation, and rollback after a batch insertion failure.
- `AuctioneerStats/Components/Layout/MainLayout.razor` provides the shared dashboard shell.
- `AuctioneerStats/wwwroot/css/app.css` defines the dark theme and dashboard styles.
