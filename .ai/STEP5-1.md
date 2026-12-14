# Step 5.1 — Battle.net Profession and Recipe Import

## Goal

Extend the Battle.net importer with a best-effort catalog of professions, their skill tiers, and recipes for the app's existing WoW: Forever region. Import recipes regardless of whether an auction house has observations for their ingredients or outputs.

## Deliverables

### Profession and Recipe Discovery

- Use the importer's Battle.net application credentials and the existing WoW: Forever Game Data context, starting with `static-forever-eu` and `en_GB`.
- Fetch `/data/wow/profession/index` to discover the professions Battle.net exposes. Fetch `/data/wow/profession/{professionId}` for each profession to discover its skill tiers.
- Import every skill tier listed in each profession's detail response, using each distinct tier ID once. Tier names are display labels.
- Fetch `/data/wow/profession/{professionId}/skill-tier/{skillTierId}` for each listed tier. Collect the recipe IDs from the tier's categories and fetch each eligible recipe individually at `/data/wow/recipe/{recipeId}` on the configured regional API host. Fetch a recipe once per pass even if several categories or tiers list it. Store tier membership only.
- Import a recipe definition only when Battle.net supplies its full ingredient list with at least one ingredient, at least one output item, and quantities for all ingredients and outputs. Require a `BattleNetItem` entry for every ingredient and output in the recipe's namespace and locale. Require every supplied fixed quantity and range bound to be strictly positive. Preserve valid fixed quantities and ranges. Skip incomplete definitions without inferring quantities.
- Verify the tier names and recipe fields returned in the existing region. Blizzard documents the endpoint family for Retail, and a third-party check reports that all four paths work in the US Forever namespace. Catalog coverage depends on what Battle.net exposes. [Blizzard API patch notes](https://us.forums.blizzard.com/en/blizzard/t/world-of-warcraft-api-patch-notes-20200414/5680) · [WoWDB Forever API observations](https://wowdb.dev/forever-api)

### Request Limits

- Across profession index, profession detail, skill tier, and recipe detail requests, including retries, start at most 10 requests in any one-second window and allow at most 10 in flight. Honor the existing importer backoff for Battle.net rate limiting and `Retry-After`.

### Refresh and Retry

- Run a catalog check on importer startup after database initialization and cleanup. Check the profession index, each listed profession, and each listed tier. Fetch recipe details for newly discovered recipes, outstanding failed requests, and saved recipes due for refresh. Changes confined to a fresh recipe's detail can be picked up when that detail becomes due.
- Check the catalog weekly. Fetch missing records and refresh records that the hourly cleanup could delete before the next weekly check, accounting for its one-hour lookahead. Apply the same cleanup window to decide which saved recipe details are due on startup. Catalog checks run independently of new commodity observations.
- Store Battle.net's `Last-Modified` in UTC when supplied and use it in `If-Modified-Since` on a subsequent request. A successful response with a valid record body sets the UTC download timestamp. HTTP 304 leaves the download timestamp intact. If a record is due for refresh before cleanup and a conditional request returns HTTP 304, fetch it without the validator to obtain a new download. Also request the full record if cleanup removes the saved body during revalidation.
- Retry failed requests on the next importer cycle that can make Battle.net requests. Keep successful downloads when sibling requests fail. Use persisted discovery and freshness data to resume outstanding work after a restart.
- Reconcile memberships from successful, valid discovery responses. Remove a tier's membership when its listing omits a previously listed recipe or the profession stops listing the tier ID. Delete a recipe definition once its last tier stops listing it. Failed or malformed listings leave their existing memberships in place until a successful check reconciles them or cleanup expires them.
- A recipe detail HTTP 404 removes the saved definition and its ingredient and output rows. Keep the tier reference and retry the detail on the next eligible importer cycle. A recipe detail response with a missing or empty ingredient list, missing outputs, or missing or non-positive quantities also removes the definition and its dependent rows. Retain the tier reference and reconsider the rejected detail at the next weekly check. Other request failures leave existing definitions eligible until expiry and follow the normal retry policy.
- When any ingredient or output lacks a matching item entry, remove the saved definition and retain its tier reference for the next weekly check.

### Catalog Storage and Retention

- Add an in-place EF Core migration in `Core`. Scope catalog records to `(Namespace, Locale)` and use Battle.net IDs within that scope.
- Remove definitions imported by earlier versions that have no ingredients, contain a non-positive fixed quantity or range bound, or reference an unknown item in their namespace and locale. Preserve their tier memberships for rediscovery. Remove definitions whose item metadata expires during cleanup.

| Record | Identity and contents within its scope |
| --- | --- |
| Profession index | One index per scope with the discovered profession IDs. |
| Profession | `ProfessionId`, name, and discovered skill tier IDs and names. |
| Skill tier | `(ProfessionId, SkillTierId)`, name, and membership by `RecipeId`. A membership can exist while recipe detail is unavailable. |
| Recipe definition | `RecipeId` and name. Each definition owns its ingredient and output rows. |
| Ingredient and output | Each row carries the recipe ID, a Battle.net item ID, and the supplied quantity or quantity bounds. Item metadata must exist in the recipe's scope. Auction observations are optional. |

- Persist UTC download times, available validators, and the request outcome needed for retries with the corresponding resource. Memberships inherit the download timestamp of the tier listing that produced them. Ingredient and output rows inherit the recipe definition's timestamp. The existing [hourly cleanup job](STEP1-6.md) expires catalog data after 30 days.
- Apply relationship changes and recipe definition replacements or removals transactionally. When [Step 5.3](STEP5-3.md#recipe-profit-cache) adds the profit cache, invalidate an affected recipe's profit entries in the same transaction that changes, removes, or expires its definition.

### Dashboard Metric

- Add **Tracked Recipes** alongside **Tracked Items** on the dashboard. Count distinct Battle.net recipe IDs with a retained definition, regardless of tier memberships, auction observations, or the selected house. Read the current count from SQLite when the dashboard loads and show zero for an empty catalog. [Dashboard metrics](STEP2.md#dashboard)

## Acceptance Checks

- With simulated Battle.net responses and migrated SQLite, verify the full request sequence and a single detail request for a recipe referenced by multiple categories or tiers. Cover a profession with multiple tiers that mix prefixed and unprefixed names, a profession with one unprefixed tier, and a profession with no tiers.
- Verify that the combined requests obey both limits and that the importer honors Battle.net backoff.
- Verify that the catalog preserves Battle.net IDs, item relationships, and supplied quantities when there are no auction observations for any recipe item. Verify that a recipe is skipped when its ingredient list, outputs, or any required quantity is missing. Cover a zero ingredient quantity, a zero output quantity, a range starting at zero, and rejection of an explicitly empty ingredient list even when the output quantity is positive.
- Verify that metadata from a different namespace or locale cannot satisfy the recipe import. Check that the retained tier membership allows a later import after matching metadata arrives and that cleanup removes a recipe whose item metadata expires.
- Verify that the dashboard shows zero for an empty recipe catalog. After import, verify that it counts a recipe shared by multiple tiers once and counts complete definitions even before auction snapshots are available.
- With a controlled clock, verify that startup rechecks discovery, downloads new and due details, and retries pending details while reusing fresh definitions. Verify the weekly cleanup window and retry after a failed request or restart. Verify that HTTP 304 leaves the timestamp intact and that a full download renews a revalidated record that was due for refresh. Verify that expiry uses the UTC download timestamp when `Last-Modified` is different.
- Verify that an authoritative response can remove a tier ID, a tier membership, or an incomplete recipe definition and its dependent rows. Verify that a recipe shared by multiple tiers remains available when only one tier drops it. Verify that a recipe detail HTTP 404 removes the recipe and its dependent rows, preserves the tier reference, and retries the detail on the next eligible cycle. Verify that other download failures leave previously saved relationships and definitions intact.
- Verify that a recipe refresh can remove a saved definition with a now-invalid quantity. Verify that upgrading an existing database drops invalid definitions and their item rows while retaining tier memberships and valid definitions.

## Scope boundary

Step 5.1 covers catalog import, retention, and the dashboard recipe count. The crafting explorer, profit calculations and cache, screener results, and item-page links follow in [Steps 5.2–5.5](STEP5.md#milestones).
