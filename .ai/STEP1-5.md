# Step 1.5 — Import Battle.net Item Data

## Goal

Enrich the commodity snapshots from [Step 1.4](STEP1-4.md) with item metadata and icons from the WoW: Forever Game Data API. Keep saved commodity observations by item ID while metadata is unavailable.

## Import trigger and batch requests

- After the commodity import cycle commits its new `CommoditySnapshot` records, collect distinct item IDs from their new `CommodityObservation` rows per game data context. Failed imports, unchanged responses (HTTP 304), and empty snapshots contribute no IDs. Observations from earlier snapshots do not trigger lookups on their own. Metadata and icon lookup outcomes are independent of the committed commodity import.
- From those IDs, build an item search list for missing item data and an appearance search list for missing icons. An item with saved metadata and a missing icon remains eligible for appearance search whenever a new snapshot includes that item. Check persisted item data and icons each time so retry eligibility survives restarts.
- Use the importer application credentials and the applicable static namespace, beginning with `static-forever-eu` and locale `en_GB`. Query `/data/wow/search/item` in bounded batches using the OR filter `id=1|2|3|67`. Run the `/data/wow/search/item-appearance` batches in parallel with the item search batches when both lists have candidates. Verify the appearance filter and result-to-item mapping during implementation. Honor API rate limits for both searches.
- Upsert item ID, name, class, subclass, quality, and base item level in SQLite. Save available icon information against the corresponding item and allow an empty icon value. Retain the namespace, locale, and UTC download timestamps. Join observations to metadata by item ID and game data context.
- For each requested ID absent from a successful item search response, log a warning with the item ID and game data context. Leave the item data entry absent. A missing appearance still allows the item metadata to be saved. Retry a missing item or icon, including after a failed lookup request, when a later successful import adds a commodity observation for that same item in the applicable game data context.
- Add an in-place EF Core migration in `Core`. Downloaded metadata and icon information expire 30 days after their UTC download timestamps and are removed by the [hourly cleanup job](STEP1-6.md). Expiration preserves commodity observations. Look up expired metadata or icons again when a new snapshot includes the item after cleanup.

## Class and subclass labels

- Alongside item enrichment for new observations, download the regional `/data/wow/item-class/index` and use `/data/wow/item-class/{classId}` to resolve subclass labels. Use the same application credentials, static namespace, locale, request pacing, and shared backoff as the item catalog.
- Persist class names by namespace, locale, and class ID. Scope subclass IDs to their parent class. Cache the index for 30 days from its UTC download and expire its dependent labels with it. Retry missing class details on later enrichment cycles without losing successful metadata. Keep observations and items independent of label availability.
- Use the matching regional labels when available and show numeric IDs otherwise. Add a migration that preserves existing items and snapshots.

## Item visibility in later UI steps

- Users find auction statistics through item-name search. An item without imported metadata has no searchable name, so it stays out of search results and its auction statistics remain unavailable to users until metadata is imported. Saved observations become available for the item once Blizzard supplies its metadata and a subsequent lookup succeeds.
- When metadata exists and the icon is missing, display the item and its statistics with an empty icon area.

## Acceptance

- Verify class index and detail requests, scoped subclass labels, cache reuse, retry after partial failure, and retention using simulated Battle.net responses.

- With simulated Battle.net responses and migrated SQLite, verify that lookups start after a snapshot commit with observations and that failed imports, HTTP 304 responses, and empty snapshots contribute no lookup candidates.
- Verify that the candidate lists deduplicate IDs across newly saved snapshots in the same context. Verify that item search uses OR batches and that appearance searches run in parallel when both lists have candidates.
- Verify that an omitted item produces a warning and that successful item data can be saved without an icon. Verify that a new snapshot containing only other items triggers no retry for the missing item or icon, and that a new snapshot containing the affected item retries its missing data, including after a restart or failed lookup. Verify that the icon retry works when metadata is already saved and runs without a new item search for that ID.
- Verify that failures and expiration preserve commodity observations and that a later successful lookup enriches existing observations.
- During implementation, verify live item and appearance search responses for auctioned IDs, including how the API reports a requested ID with no item metadata.

## Scope boundary

Implement Battle.net item metadata and icon imports in this step. Apply the visibility and empty icon area requirements when later steps build the search and statistics UI. Crafting recipes and variant-specific item stats are outside this step.
