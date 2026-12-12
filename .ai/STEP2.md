# Step 2 — Show Battle.net Import Metrics

## Goal

Use the Battle.net accounts and the auction data already stored by the importer to populate the dashboard and shared header.

## Dashboard

- **Tracked Items** shows the distinct item IDs in retained `CommodityObservations` across all imported auction houses. An item contributes once even if it appears at multiple prices, in multiple houses, or in multiple snapshots.
- **Imported Snapshots** counts retained `CommoditySnapshots`, one per saved house response. A successfully stored empty snapshot counts. Failed attempts and HTTP 304 responses create no snapshot. Show attempt details on [Import History](STEP1-4.md#import-history).
- **Users** counts all registered `BattleNetUsers`. Each account contributes once regardless of how many guild domains or sessions it has.
- Read the counts from SQLite when the dashboard loads. Show zero for an empty result and use tabular figures for the values.
- When there are no snapshots, explain that auction data will appear after the first Battle.net import.
- Remove the obsolete file-upload links from the dashboard, shared navigation, and error pages.

## Shared Header

- Show **Last Import** using the latest retained `CommoditySnapshot.DownloadedUtc`. Display `Never` when no snapshot is saved. Display the timestamp in the browser's timezone when available and label the UTC fallback.
- Keep the link to `/import-history` for the status of individual cycles and house attempts.

## Database

Use the existing Battle.net account and commodity tables through `IDbContextFactory<AppDbContext>`. This step only reads existing data and requires no schema migration. The app applies pending migrations at startup. [Database migration policy](CONTEXT.md#database-migration-policy)

## Acceptance

- In a migrated test database, verify zero snapshots and tracked items before the first import, and verify that the user count reflects all saved accounts.
- Persist two snapshots that share an item and a third empty snapshot. Open the dashboard and verify that the shared item counts once, all three snapshots count, and the header uses the newest download time.
- Verify that failed attempts and unchanged responses leave the snapshot count and timestamp unchanged. Reload the page after a successful import or retention cleanup and verify that it reflects the current saved data.
