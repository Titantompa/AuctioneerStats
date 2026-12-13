# Step 4 — Observed Items and Quality Badges

## Goal

Show items with both regional Battle.net metadata and retained commodity observations. Display the imported item icon when available and use a quality-colored border and name. Keep the bordered square empty when the icon is missing or fails to load.

## Item Metadata

- Reuse the [Battle.net importer](STEP1-5.md) and [item lookup](STEP3-4.md#item-lookup). Resolve each `BattleNetItem` by `(Namespace, Locale, ItemId)` using `static-forever-{region}` and `en_GB`. No additional import or schema migration is needed.
- Resolve the optional `BattleNetMedia.IconUrl` using the item's `Namespace`, `Locale`, and `MediaId`, with `MediaType` set to `item`. A missing media ID, missing media row, or empty URL leaves the icon unavailable. Item eligibility depends only on metadata and observations.
- Extend `ItemLookupMatch` to return `Quality`, `BaseItemLevel`, and the optional `IconUrl` with its existing item fields. Resolve the detail icon from the same regional `BattleNetItem` that `AuctionBrowser.GetItemAsync` uses for the header. Use the selected house's region, or the first available house's region in the existing order while the user is choosing a house.
- Use the regional `BattleNetItemClass` and `BattleNetItemSubclass` names in the screener and detail page. Resolve subclasses by `(ClassId, SubclassId)` within the item's namespace and locale. Keep the `Class {id}` and `Subclass {id}` fallbacks for missing labels.

## Item Visibility and Reference Data

- Preserve the literal case-insensitive name search and category filters in `ItemLookupService`. Return one result per item with a matching `CommodityObservation` in any retained snapshot for the selected `(Region, HouseId)`. An item can still appear when absent from the latest snapshot.
- The dashboard's Tracked Items count includes every distinct item ID with a retained commodity observation, regardless of metadata availability. Count each ID once across all regions and auction houses. [Step 2 metrics](STEP2.md)
- Keep the [item route](STEP3-6.md) at `/item/{ItemId:int}` and preserve the Wowhead link. Offer houses with retained observations and matching regional metadata. Return `404` when there are no matching houses in the requested region or the requested house is outside those choices. Show the analytics empty state when a valid selected house has no eligible statistics.
- Resolve metadata at query time so new, updated, or expired Battle.net rows affect results without changing observation history. Apply the same eligibility rule in subsequent item views.

## Item Badge

- Add `WoWAHStats/Components/Shared/WowItemBadge.razor` with item ID, name, optional quality string, optional icon URL, size (`sm` 24 px, `md` 32 px, `lg` 44 px), and an optional link to analytics.
- Render the stored HTTPS icon URL as an image with `alt=""` because the badge already displays the item name. When the URL is unavailable or the browser fails to load it, render the same empty bordered square at the badge's icon size and mark it `aria-hidden="true"`.
- Match the rounded border and item-name colors to `BattleNetItem.Quality` whether the square contains an image or is empty. Use gray for `POOR`, slate for `COMMON`, green for `UNCOMMON`, blue for `RARE`, purple for `EPIC`, amber for `LEGENDARY`, and rose for `ARTIFACT`. Use Common styling for missing or unknown values.
- Use the small linked badge in the dashboard screener with the class and subclass subtitle. Carry the region and house ID in the item link. Use the large unlinked badge in the detail header alongside the base item level and ID.

## Acceptance Checks

- Verify that an observed item with matching metadata appears once in its house's screener and opens its detail page. Verify that metadata from another region or locale cannot qualify the item. Exclude items with only one source from lookup and return `404` for them on the regional item route.
- Verify that the tracked count includes distinct observed IDs with or without matching metadata. Check that metadata changes leave the count steady while the observations are retained.
- Verify that adding, updating, or expiring metadata changes visibility or displayed values while preserving observations. Check the name, class and subclass IDs, quality, and base item level against the regional `BattleNetItem` row.
- Verify that the screener and detail page use the stored HTTPS URL from the matching item media row. Seed the same media ID under a different namespace, locale, or media type to verify that those rows cannot supply the icon. Check the rendered image URL and empty `alt` text using synthetic data.
- Verify that a detail link with house choices across regions uses the first available house's region for both the header metadata and icon. After choosing a house, verify that both resolve from the selected house's region.
- Verify that an eligible item with no media ID, no matching row, or no URL still appears in both views with an empty bordered square. Verify that `ARTIFACT` uses rose, unknown quality uses slate, and item links preserve the selected region and house. [Integration test conventions](CONTEXT.md#integration-tests)
- In a browser test, fail a request for a stored icon URL and verify that the badge shows the same empty bordered square as a badge with no URL.

## Implementation Handoff

- Update [STATE.md](STATE.md) after implementing and verifying the step.
