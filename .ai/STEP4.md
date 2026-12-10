# Step 4 — Scanned Items and Quality Badges

## Goal

Show an item only when it exists in the current `ItemData` catalog and has a saved auction listing from an imported scan. Use `ItemData` as the source of item metadata. Render each item's quality using a colored name and an empty bordered square. Defer item icon lookup and image loading until after [Step 8](STEP8.md).

## Item Metadata Import

- Extend the existing manual [item database import](STEP3-6.md) and apply an in-place `ExpandItemDataMetadata` migration. Keep the current mappings for item ID, name, class label, and subclass label. Import `item_level` and `quality` by header name into nullable numeric fields. Require both headers and keep valid items with blank or invalid values, storing null for unknown metadata.
- Store the canonical numeric WoW class and subclass IDs on `ItemData`. The current CSV documents category labels without numeric ID columns. Resolve the labels during the reference import using a WoW Forever category mapping, keyed by class for subclass lookup. Store null for unresolved IDs and retain any imported labels. Use reference IDs and labels for display and filters.
- Use `ItemData` for names, category IDs and labels, item levels, and quality. Reuse the existing `AuctionEntry.ItemDataId` relationship for imported scan data. Keep saved auction rows and their item IDs when a reference row is absent or removed.
- Make the first manual import after migration process the full CSV even if its bytes are unchanged, so previous installations populate the new metadata.

## Item Visibility and Reference Data

- In `ItemLookupService`, return one result per matching `ItemData` row with at least one linked saved listing in the selected faction. Search and filter on the reference fields. A listing from any earlier scan qualifies even when the item is absent from the latest faction scan.
- Apply the same two-source eligibility rule to the dashboard's distinct tracked item count across all factions and to `/item/{ItemId:int}`. The item route returns `404` if either source is absent. Offer factions with saved entries for the item and preserve the Wowhead item link.
- Keep reference replacement and auction relinking in one transaction. Existing listings become eligible when a matching reference row is added, and cease to be eligible when the row is removed. Apply the same eligibility rule in subsequent item views.

## Item Badge

- Add `Components/Shared/WowItemBadge.razor` with item ID, name, optional quality, size (`sm` 24 px, `md` 32 px, `lg` 44 px), and an optional link to analytics.
- Render an empty CSS square in the icon slot and mark it `aria-hidden="true"`. Use a rounded border and matching item-name colors. Use gray for Poor (0), slate for Common (1), green for Uncommon (2), blue for Rare (3), purple for Epic (4), and amber for Legendary (5). Use Common styling when quality is unknown.
- Use the small linked badge in the dashboard screener with the class and subclass subtitle. Carry the selected faction in the item link. Use the large unlinked badge in the detail header alongside the item level and ID.

## Acceptance Checks

- Verify that a linked item appears in the screener for its scanned faction and opens its detail page. Verify that an item present in just one source is excluded from lookup and the tracked item count and returns `404` on the item route.
- Verify that migration preserves existing uploads and that the first manual import backfills the new reference metadata with an unchanged item CSV. Use conflicting fixture values to verify that names, category IDs and labels, item level, and quality come from `ItemData`, including after another scan is imported.
- Verify that category mapping uses the parent class for subclass lookup and leaves unknown IDs null. Verify that adding, updating, or removing a reference row changes item visibility or metadata as applicable while preserving saved auction history.
- Verify that the screener and item page render an empty square styled by `ItemData.Quality` and preserve faction in item links. [Integration test conventions](CONTEXT.md#integration-tests)

## Implementation Handoff

- Generate the migration with `dotnet ef migrations add ExpandItemDataMetadata --project AuctioneerStats/AuctioneerStats.csproj --output-dir Data/Migrations`.
- Update [STATE.md](STATE.md) after implementing and verifying the step.

