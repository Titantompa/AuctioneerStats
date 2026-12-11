# Step 4 — Scanned Items and Quality Badges

## Goal

Show an item only when it exists in the current `ItemData` catalog and has a saved auction listing from an imported scan. Use `ItemData` as the source of item metadata. Render each item's quality using a colored name and an empty bordered square. Defer item icon lookup and image loading until after [Step 8](STEP8.md).

## Item Metadata Import

- Extend the existing manual [item database import](STEP3-6.md). Keep the current mappings for item ID, name, class label, and subclass label. Require the `item_level` and `quality` headers and resolve both columns by name. Store item level as a required integer and quality as a nullable integer. Keep items with blank or invalid quality and store null for unknown quality.
- If a catalog item has a missing, blank, or invalid `item_level`, fail the entire import and report the item ID and invalid field. Preserve the active catalog, auction links, and catalog import record on failure.
- Require the `subclass` header and accept empty values, including an omitted trailing field. Store an empty string without logging an error, and show only the class label when the subclass is blank.
- Use `ItemData` for names, class and subclass display labels, item levels, and quality. Match the scan's `AuctionEntry.ItemId` to `ItemData.ItemId` and reuse `AuctionEntry.ItemDataId` to store the link. Keep saved auction rows and their item IDs when a reference row is absent or removed.
- Apply the `ExpandItemDataMetadata` migration in place. Within the migration, delete every `ItemData` row and clear `ImportedItemDatabases` before adding the required item-level column. The existing foreign key sets `AuctionEntry.ItemDataId` to null while preserving saved auction rows, their scanned item IDs, and upload history.
- The first manual import after migration downloads and processes the full CSV, even if its bytes are unchanged. That import restores the catalog and relinks matching auctions. Resume normal ETag revalidation after the first successful import.

## Item Visibility and Reference Data

- In `ItemLookupService`, search `ItemData.Name` by case-insensitive substring and return one result per matching row with at least one linked saved listing in the selected faction. The dashboard uses class and subclass labels for display. A listing from any earlier scan qualifies even when the item is absent from the latest faction scan.
- Apply the same two-source eligibility rule to the dashboard's distinct tracked item count across all factions and to `/item/{ItemId:int}`. The item route returns `404` if either source is absent. Offer factions with saved entries for the item and preserve the Wowhead item link.
- Keep reference replacement and auction relinking in one transaction. Existing listings become eligible when a matching reference row is added, and cease to be eligible when the row is removed. Apply the same eligibility rule in subsequent item views.

## Item Badge

- Add `Components/Shared/WowItemBadge.razor` with item ID, name, optional quality, size (`sm` 24 px, `md` 32 px, `lg` 44 px), and an optional link to analytics.
- Render an empty CSS square in the icon slot and mark it `aria-hidden="true"`. Use a rounded border and matching item-name colors. Use gray for Poor (0), slate for Common (1), green for Uncommon (2), blue for Rare (3), purple for Epic (4), amber for Legendary (5), and rose for Artifact (6). Use Common styling when quality is unknown.
- Use the small linked badge in the dashboard screener with the class and subclass subtitle. Carry the selected faction in the item link. Use the large unlinked badge in the detail header alongside the item level and ID.

## Acceptance Checks

- Verify that a linked item appears in the screener for its scanned faction and opens its detail page. Verify that an item present in just one source is excluded from lookup and the tracked item count and returns `404` on the item route.
- Verify that migration clears the catalog and its import record, clears auction links, and preserves existing auctions and upload history. Verify that the first manual import sends no `If-None-Match` header, restores the catalog from an unchanged item CSV, and relinks matching auctions. Verify that names, class and subclass labels, item level, and quality come from `ItemData`, including after another scan is imported.
- Verify that a missing, blank, or invalid item level fails the entire import with an error identifying the item and preserves the catalog, links, and import record. Verify that blank or invalid quality is stored as null.
- Verify that adding, updating, or removing a reference row changes item visibility or metadata as applicable while preserving saved auction history.
- Verify that the screener and item page render an empty square styled by `ItemData.Quality`, that Artifact uses rose while unknown quality uses slate, and that item links preserve the selected faction. [Integration test conventions](CONTEXT.md#integration-tests)

## Implementation Handoff

- Generate the migration with `dotnet ef migrations add ExpandItemDataMetadata --project AuctioneerStats/AuctioneerStats.csproj --output-dir Data/Migrations`.
- Update [STATE.md](STATE.md) after implementing and verifying the step.

