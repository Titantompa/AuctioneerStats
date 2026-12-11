# Step 1.5 — Import Battle.net Item Data

## Proposed scope

Enrich the commodity snapshots from [Step 1.4](STEP1-4.md) with item metadata from the WoW: Forever Game Data API. Observations remain usable by item ID while a lookup is pending or unavailable.

- Start with distinct item IDs from current auction snapshots. Look up `/data/wow/item/{itemId}` in `static-forever-eu`, using the application's importer credentials. Start with one locale, `en_GB`.
- Upsert item ID, name, class, subclass, quality, and base item level in SQLite. Retain the namespace and locale context and the UTC time metadata was fetched. Join observations by item ID and the applicable game data context.
- Import new IDs after successful auction imports and refresh known items on a slower schedule. Deduplicate IDs across houses within the same game data context, bound requests per cycle, and carry pending work across restarts. Let an item lookup fail independently of the auction import.
- Treat HTTP `404` as an unavailable item and delay the next attempt. Keep the auction and its item ID. Retry temporary failures separately and honor API rate limits. The Forever API has returned `404` for item IDs present in live auction responses. [Firsthand WoW: Forever API observations](https://us.forums.blizzard.com/en/blizzard/t/wow-forever-api-what-works-so-far-plus-a-ts-client/60334)
- Add an in-place EF Core migration in `Core`. A successful metadata download sets the UTC download timestamp. Metadata expires 30 days after that timestamp and is removed by the [hourly cleanup job](STEP1-6.md). Expiration leaves the commodity observations available by ID.

## Acceptance

- With simulated Battle.net responses and migrated SQLite, verify that an item shared across houses in the same game data context is fetched once when due, that successful metadata enriches existing observations, and that unavailable, failed, and expired lookups leave observations intact.
- Verify that a restart resumes pending lookups from persisted state and that refreshing metadata updates its existing row. During implementation, verify live responses for a resolvable auctioned item and an unavailable ID.

## Decisions for review

- Start with auctioned IDs or include items that have never appeared in a snapshot. The proposed scope starts with auctioned IDs.

## Scope boundary

Use this specification as the source of requirements for Battle.net item imports. Review and update later steps to use the new data sources in a separate phase. Search UI, icons, crafting recipes, and variant-specific item stats are outside this step.
