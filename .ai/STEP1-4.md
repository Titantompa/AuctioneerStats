# Step 1.4 — Import Battle.net Auctions

## Goal

Build a rolling 30-day time series of posted commodity prices and quantities for seasonality analysis. Each snapshot records the units offered at each price for one auction house at one point in time. This is a measure of posted supply.

## Import targets and auction-house index

- At the start of each import cycle, read the distinct region and ruleset pairs in `BattleNetUserDomains` from the [Step 1.2 follow-up](STEP1-2.md#follow-up-for-step-14). All users in a domain share its import. With no saved domains, skip Battle.net auction requests. Cleanup runs independently in [Step 1.6](STEP1-6.md).
- Populate the auction-house index before fetching commodities. Fetch `GET /data/wow/ruleset/{rulesetId}/auctions/` with the trailing slash, using the regional API host and `dynamic-forever-{region}` namespace. Persist the returned house IDs and names, the queried domain, and the UTC timestamp of the successful download. Fetch an index when first needed for a new domain and refresh it daily. If a refresh fails, use the most recent saved index for that domain if it is still available and younger than 30 days. A failed refresh leaves the saved timestamp intact. If no eligible index remains, skip commodity imports for that domain until the index is available. [Firsthand WoW: Forever API observations](https://us.forums.blizzard.com/en/blizzard/t/wow-forever-api-what-works-so-far-plus-a-ts-client/60334)
- Use the house ID mapping below to identify each known house's ruleset and display name. Select houses that appear in a successful discovery and match a requested region and ruleset. If the same house appears through multiple ruleset indexes in one region, fetch and store its commodity snapshot once per cycle. Keep different regions separate. Verify the mapping and index behavior during implementation. [Firsthand auction-house mapping report](https://us.forums.blizzard.com/en/blizzard/t/wow-forever-auction-api-what-do-the-5-sets-of-auction-house/60822)

The reported Forever ruleset IDs are PVP (`1`), Normal (`2`), RP (`3`), Hardcore (`4`), and RP PVP (`15`). [Firsthand ruleset mapping report](https://us.forums.blizzard.com/en/blizzard/t/wow-forever-auction-api-what-do-the-5-sets-of-auction-house/60822)

| House ID | Display name |
| --- | --- |
| 110 | Alliance PVP |
| 111 | Alliance Normal |
| 112 | Alliance Hardcore |
| 113 | Horde PVP |
| 114 | Horde Normal |
| 115 | Horde Hardcore |
| 116 | Blackwater PVP |
| 117 | Blackwater Normal |
| 118 | Blackwater Hardcore |
| 119 | Alliance RP |
| 120 | Horde RP |
| 121 | Blackwater RP |
| 123 | Alliance RP PVP |
| 124 | Horde RP PVP |
| 125 | Blackwater RP PVP |

## Commodity snapshots and retention

- Fetch commodity observations from `GET /data/wow/ruleset/{rulesetId}/auctions/{houseId}/commodities` for the houses discovered in the index. Persist item ID, unit price in integer copper, and the total posted quantity for each item and price in the snapshot. Import can run before item metadata is available.
- Reuse the hosted importer and application credentials from [Step 1.3](STEP1-3.md). Use the import requests as the connectivity check, hold token material in memory for the cycle, and record outcomes through the existing `Importer` audit trail.
- Run the commodity import on startup and repeat at the configured `BattleNet:CommodityPollingInterval`. Keep the original 30-minute cadence as the default (`00:30:00`) so existing deployments retain their schedule. Read and validate the `TimeSpan` at startup. Deployments can override it through `appsettings.json` or the `BattleNet__CommodityPollingInterval` environment variable.
- Keep import cycles from overlapping and honor Battle.net rate limits. An HTTP 429 response without `Retry-After` uses a fixed 30-minute backoff regardless of the polling interval.
- Append each successfully imported snapshot atomically. Record the UTC download timestamp and any upstream snapshot time separately. Each observation inherits the download timestamp from its snapshot. A valid empty response records a snapshot with zero quantities. Use HTTP validators where available to avoid reimporting a response confirmed unchanged by the API. Failed or malformed responses add no observation. Other houses can still succeed independently.
- Each index download and commodity snapshot expires 30 days after its UTC download timestamp. New snapshots, unchanged responses, and changes to import targets leave earlier snapshots on their original expiry schedule. [Step 1.6](STEP1-6.md) removes expired data and data that would expire before the next hourly run.
- Add an in-place EF Core migration in `Core`.

## Import history

- Record import cycles and per-house attempts in dedicated tables. Capture the region, ruleset, house, outcome, HTTP status, listings processed, observations saved, downloaded bytes, and elapsed processing time. Keep `AuditEvent` as a text log.
- Add a protected `/import-history` page linked from the main menu. Show the last 30 days of cycles newest first, 50 per page, with expandable per-house results. Start recording structured history with the new migration.

## Acceptance

- With simulated Battle.net responses and migrated SQLite, verify index discovery before the first commodity request for a new domain, daily index refresh, fallback to a saved index younger than 30 days on refresh failure, and skipping imports when the saved index is expired or missing.
- Verify that the house mapping selects the requested ruleset's houses and that repeated appearances of the same regional house cause one fetch per cycle.
- Verify that the commodity job runs at startup and repeats at both the default 30-minute interval and a custom interval. Verify that invalid polling intervals fail startup.
- Verify that two observations of the same item and unit price at different snapshot times are stored independently and that an empty snapshot is distinguishable from a failed fetch.
- During implementation, verify the live index and commodities response shapes, shared-house behavior, and available HTTP validators.
- Verify that the history page requires sign-in, paginates cycles, excludes cycles older than 30 days, and shows persisted house metrics.

## Scope boundary

Use this specification as the source of requirements for Battle.net auction imports. [Step 2](STEP2.md) connects the dashboard to the imported data.
