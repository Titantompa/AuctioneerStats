# Step 3.6 — Render the Dashboard Screener and Item Route

## Goal

Make the screener from [Step 3.4](STEP3-4.md) usable on the dashboard and let users open the selected item's analytics page in the same faction. Use the price display from [Step 3.5](STEP3-5.md). [Step 3](STEP3.md)

## Deliverables

### `Components/Pages/Home.razor`

- Preserve the upload area and three KPI cards from [Step 2.5](STEP2-5.md). Show the Interactive Server screener when there are saved auctions.
- Start each dashboard visit with Alliance selected, including when the first upload makes the screener visible. Offer Alliance and any other factions with saved auctions. If Alliance has no saved auctions, show an Alliance empty state and let the user switch to a faction with data.
- Add partial name search and quick filters for `All`, `Trade Goods`, `Consumable`, and `Gem` using the stored numeric WoW class IDs.
- Pass the faction and active filters to `IItemLookupService`. Send the matching item IDs and faction ID to `IArbitrageAnalyticsService` in one batch, then match each summary to its display metadata by item ID.
- Use a compact vanilla CSS table with tabular numbers. Show the item's name and subtype, current minimum unit price, current units available, P5 low and high, and spread percentage. Render copper amounts with `WowMoney` and style the spread badge green at `15%` and above.
- Use a local English subtype label map keyed by `(ItemType, ItemSubType)`. Take labels from the English WoW Forever client, where `C_Item.GetItemInfoInstant(itemId)` returns the subtype label alongside the numeric class and subclass IDs. Record the client build used for the map. Display `Subclass {ID}` for an unmapped pair. [WoW Forever client API documentation](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/ItemDocumentation.lua)
- Let users sort by spread or available supply. Provide a no-results state when the active filters match zero items.
- Make each row open `/item/{ItemId}` with the selected faction carried in the link. Provide a keyboard-accessible item link.

### `Components/Pages/ItemAnalytics.razor`

- Add the Interactive Server route `/item/{ItemId:int}`. Resolve the item and faction, display them in the header, and provide a clear empty state when the requested pair is unavailable.
- Support direct links to the route. A sole available faction for the item can be selected automatically. When several are available and the link supplies none, let the user choose a faction.

### Per-file upload refresh

- After each file finishes, refresh the upload page's recent history and the visible shared latest-scan badge as applicable. On the dashboard, refresh the KPI cards, available factions, and screener rows for the selected faction and active filters. Keep the user's faction, search, category, and sort selections through the refresh.
- Include recorded failed attempts in upload history and the imported-scans KPI when that file finishes. Show updates between files in a batch.

## Acceptance Checks

- Extend the existing HTTP tests with an empty dashboard, a populated screener with both a mapped subtype and an unmapped subtype, and valid and unavailable item/faction pairs. [Existing HTTP tests](../AutoTest/AuctionPageHttpTests.cs) · [HTTP and SQLite test setup](CONTEXT.md#integration-tests)
- In a browser, verify that the dashboard starts on Alliance even when only another faction has saved auctions. Verify switching factions, category and name filters, both sort options, and badge styling at 15% and just below it.
- Open the same item from two different factions and confirm the correct faction reaches the detail page.
- Upload a batch and verify that the dashboard's KPIs, faction choices, screener rows, and shared latest-scan badge reflect each completed import as applicable, with the uploader available and the user's selections preserved. On `/upload`, verify that recorded attempts appear in recent history as each file finishes.
