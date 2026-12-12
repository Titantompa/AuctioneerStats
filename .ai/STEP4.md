# Step 4 — Observed Items and Quality Badges

## Goal

Show items with both regional Battle.net metadata and retained commodity observations. Render each item's quality using a colored name and an empty bordered square. Defer displaying item icons until after [Step 8](STEP8.md).

## Item Metadata

- Reuse the [Battle.net importer](STEP1-5.md) and [item lookup](STEP3-4.md#item-lookup). Resolve each `BattleNetItem` by `(Namespace, Locale, ItemId)` using `static-forever-{region}` and `en_GB`. No additional import or schema migration is needed.
- Extend `ItemLookupMatch` to return `Quality` and `BaseItemLevel` alongside `ItemId`, `Name`, `ClassId`, and `SubclassId`. Use the same metadata on the item page.
- Identify subclasses by `(ClassId, SubclassId)`. Use display labels when available and fall back to the numeric IDs when a label is unavailable.

## Item Visibility and Reference Data

- Preserve the literal case-insensitive name search and category filters in `ItemLookupService`. Return one result per item with a matching `CommodityObservation` in any retained snapshot for the selected `(Region, HouseId)`. An item can still appear when absent from the latest snapshot.
- Count distinct tracked item IDs across auction houses only when an observation and metadata match in the same region.
- Keep the [item route](STEP3-6.md) at `/item/{ItemId:int}`. Return `404` when the requested region lacks matching metadata or retained observations for the item. Offer houses with observations for the item and preserve the Wowhead link. Show the analytics empty state when only the selected house lacks eligible statistics.
- Resolve metadata at query time so new, updated, or expired Battle.net rows affect results without changing observation history. Apply the same eligibility rule in subsequent item views.

## Item Badge

- Add `Components/Shared/WowItemBadge.razor` with item ID, name, optional quality string, size (`sm` 24 px, `md` 32 px, `lg` 44 px), and an optional link to analytics.
- Render an empty CSS square in the icon slot and mark it `aria-hidden="true"`. Match the rounded border and item-name colors to `BattleNetItem.Quality`. Use gray for `POOR`, slate for `COMMON`, green for `UNCOMMON`, blue for `RARE`, purple for `EPIC`, amber for `LEGENDARY`, and rose for `ARTIFACT`. Use Common styling for missing or unknown values.
- Use the small linked badge in the dashboard screener with the class and subclass subtitle. Carry the region and house ID in the item link. Use the large unlinked badge in the detail header alongside the base item level and ID.

## Acceptance Checks

- Verify that an observed item with matching metadata appears once in its house's screener and opens its detail page. Verify that metadata from another region or locale cannot qualify the item. Exclude items with only one source from lookup and the tracked count and return `404` for them on the regional item route.
- Verify that adding, updating, or expiring metadata changes visibility or displayed values while preserving observations. Check the name, class and subclass IDs, quality, and base item level against the regional `BattleNetItem` row.
- Verify that both badge sizes render an empty square, that `ARTIFACT` uses rose while unknown quality uses slate, and that item links preserve the selected region and house. [Integration test conventions](CONTEXT.md#integration-tests)

## Implementation Handoff

- Update [STATE.md](STATE.md) after implementing and verifying the step.
