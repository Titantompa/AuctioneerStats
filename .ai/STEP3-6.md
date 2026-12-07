# Step 3.6 — Import the WoW Item Database

## Goal

Import the WoW item catalog so users can find current catalog items by name, class, and subclass, see their labels, and follow a Wowhead link generated from the item ID. Include catalog items that have no auction entries.

## Technical details

The application downloads the 14 MB CSV from https://gblaku.github.io/wow-forever-kb/api/items.csv. AI agents must use the header documented below, the checked-in sample, and small synthetic test inputs.

Import exactly four columns into `ItemData`.

| CSV column | Property |
| --- | --- |
| `id` | `ItemId` |
| `name` | `Name` |
| `item_class` | `Class` |
| `subclass` | `SubClass` |

### The Item Database (csv)

The CSV header contains the following columns.
id,name,hidden,junk,quality,quality_name,item_level,required_level,item_class,subclass,slot,inventory_type,classes,class_mask,bonding,is_unique,speed,min_damage,max_damage,dps,dps_approx,armor,agility,strength,stamina,intellect,spirit,attack_power,ranged_attack_power,hit,crit,haste,spell_power,healing,spell_damage,mp5,defense,dodge,parry,block,block_value,bonus_armor,fire_res,frost_res,nature_res,shadow_res,arcane_res,expertise,other_stats,effects,item_set,required_reputation,sell_price_copper,buy_price_copper,rep_rank,starts_quest,description,wowhead,estimated,source_types,source_summary,level_hint

Resolve the positions of all four required columns by name from the first line on every import. If a required header is missing, report the missing names and fail the import. Ignore all other columns, including `wowhead`.

- Fail the entire import if the CSV repeats an item ID or if zero rows pass verification. Preserve the current catalog and its import record on failure.
- Skip other rows that fail verification, including rows with a blank item name. Accept blank class and subclass values and log them at error level with the item ID and column name. Count only saved items in `NumItems`.

### Manual Activation

- Enable a private import URL when a long, randomly generated path is configured at deployment. Share the URL directly with operators and omit it from navigation, public route listings, and routine logs. Return `404` for incorrect paths and mark the confirmation page as `noindex`.
- Opening the link with `GET` displays a confirmation page. An antiforgery-protected `POST` to the same path starts the import and reports the outcome. Serialize manual imports so each request uses the current catalog's validator.
- On the first form submission, immediately remove the import button and show a labeled, indeterminate progress bar styled like the scan-data importer. Prevent repeated submissions from the page while the request is pending. Keep the progress bar visible until the POST displays the outcome.

### HTTP Revalidation and Latest Import

- Keep at most one `ImportedItemDatabase` row. Load that row and send its stored `Etag` as `If-None-Match` when available. On HTTP `304 Not Modified`, finish without database writes.
- On HTTP `200 OK`, compute the SHA-256 fingerprint of the file bytes. If the fingerprint matches the current row and the response supplies a different ETag, skip the catalog import. Delete the current import record and insert a new one with the new ETag, the same fingerprint and `NumItems`, and a fresh UTC `Timestamp`. Commit the record replacement in one transaction.
- For every other HTTP `200` response, perform a fresh import. This includes the first download, a changed fingerprint, and an identical fingerprint with an unchanged or absent ETag. After validation, replace all `ItemData` rows, reattach matching auctions, and replace the import record with the response ETag, fingerprint, saved item count, and a fresh UTC `Timestamp` in one transaction.
- A failed download or import leaves the previous catalog and its import record available.

## Deliverables

1. **`Data/Entities/ItemData.cs`**
    - Use the supplied `id` as `ItemId` (`int` primary key).
    - Store `Name` as a required string.
    - Store `Class` and `SubClass` as strings.
2. **`Data/Entities/ImportedItemDatabase.cs`**
    - Store the file hash as `Fingerprint` (`string` primary key).
    - Store the HTTP response ETag as `Etag` (`string?`).
    - Record the latest record creation time as `Timestamp` (UTC `DateTime`).
    - Save the number of persisted catalog items as `NumItems` (`int`).
3. **`Data/AppDbContext.cs`**
    - Expose each entity through its own `DbSet`. Store the current catalog snapshot in `ItemData` and its metadata in the single `ImportedItemDatabase` row.
    - Add a nullable `AuctionEntry.ItemDataId` foreign key to `ItemData.ItemId` with `ON DELETE SET NULL`. Keep `AuctionEntry.ItemId` as the required ID from the scan. When saving an auction, set the foreign key to the same ID if it exists in the catalog. After replacing the catalog, reattach matching auction entries in the same transaction. Auctions for IDs absent from the catalog remain valid, with a null foreign key.
    - Reuse the existing UTC conversion for the timestamp so SQLite reads restore `DateTimeKind.Utc`.
4. **EF Core migration**
    - Generate `AddItemDatabase` to create both tables and their primary keys, include the required `ItemData.Name` column, and add the optional auction-to-item foreign key. Include the generated migration designer and updated `AppDbContextModelSnapshot`.
    - Apply the migration through `DatabaseInitializer` at app startup. Under the current policy, the first startup with this migration pending recreates `{DataDirectory}/auctionstats.db`. Existing auction scans, upload history, and cached statistics will be cleared, and the full migration chain will create the new schema. Once all migrations are applied, later startups preserve the database. [Database replacement policy](CONTEXT.md#database-replacement-policy)
    - Keep the CSV download and import in the application workflow after schema initialization. This lets the migration run in an offline environment and keeps the import trigger independent of the schema change.
5. **Item lookup**
    - Search the current `ItemData` snapshot and return one match per matching `ItemId` with its catalog name, class, and subclass. Use a case-insensitive literal substring match on `ItemData.Name`. Use `ItemData.Class` and `ItemData.SubClass` for category filters. Require a parent class for a subclass filter.
    - Include matching catalog items regardless of auction history or selected faction. Use each returned `ItemId` to request auction statistics for the selected faction. Items absent from the current catalog are inaccessible through item search and detail pages, even when historical auctions exist.
    - Generate the Wowhead URL as `https://www.wowhead.com/forever/item={ItemId}` when displaying the link. [Dashboard and item route](STEP3-7.md)

Run from the repository root to generate the migration.

```powershell
dotnet ef migrations add AddItemDatabase --project AuctioneerStats/AuctioneerStats.csproj --output-dir Data/Migrations
```

## xUnit Test Cases

- Use [`AutoTest/TestData/item_database_sample.csv`](../AutoTest/TestData/item_database_sample.csv) as the mocked HTTP response body for a successful import. Follow the existing fixture convention in `AutoTest.csproj` to copy it to the test output directory. Verify that the four mapped fields and the saved item count match the fixture.
- Apply the migrations to a fresh SQLite database. Save synthetic rows in both new tables and verify that they round-trip, that the primary keys reject duplicates, and that `Timestamp` is read with `DateTimeKind.Utc`.
- Seed an auction scan in a temporary SQLite file at `SplitScreenerSlotStatCache`. Verify that app startup applies `AddItemDatabase`, creates both tables, and clears the old scan under the database replacement policy. Save catalog rows and import metadata in the migrated database, restart with all migrations applied, and verify that both survive. [Existing startup tests](../AutoTest/DatabaseInitializationTests.cs)
- Use synthetic CSV responses with reordered columns and invalid rows. Verify that imports succeed without a `wowhead` column, that names are saved, that rows with blank names are skipped, and that blank class and subclass values are saved and logged at error level. Verify that duplicate IDs, missing required headers, zero valid rows, and request failures preserve the current catalog and its import record.
- Verify that opening the configured activation URL displays the confirmation page without fetching the CSV, submitting the form starts the import, and an incorrect path returns `404`.
- In a browser with a delayed catalog response, verify that submitting the form immediately replaces the button with progress, a rapid double-click sends only one POST, and the outcome replaces the progress display.
- Test a first import, HTTP `304`, and HTTP `200` with a changed fingerprint or with identical bytes and a different, unchanged, or absent ETag. Verify the outgoing conditional header when available, that every successful import or record replacement leaves exactly one import record, and that a different ETag with identical bytes replaces only that record. Verify that HTTP `304` leaves both tables untouched.
- Verify that name, class, and subclass lookup returns matching catalog IDs before the first auction scan. Import auctions for catalogued and uncatalogued IDs and verify that auction names cannot affect lookup results. Verify that catalog replacement leaves auction entries intact, updates the optional links when a matching catalog ID is added or removed, and excludes removed IDs from lookup even when their auctions remain stored.
