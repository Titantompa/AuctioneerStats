# Step 3.7 — Render the Dashboard Screener and Item Route

## Goal

Make the screener from [Step 3.4](STEP3-4.md) usable on the dashboard and let users open the selected item's analytics page in the same faction. Use the price display from [Step 3.5](STEP3-5.md). [Step 3](STEP3.md)

## Deliverables

### `Components/Pages/Home.razor`

- Preserve the upload area and three KPI cards from [Step 2.5](STEP2-5.md). Show the Interactive Server screener when there are catalog items or saved auctions.
- Start each dashboard visit with Alliance selected, including when the first upload makes the screener visible. Offer Alliance and any other factions with saved auctions. When Alliance has no saved auctions, show its empty state for auction data alongside any matching catalog rows and let the user switch to a faction with data.
- Search by partial `ItemData.Name` and refresh results automatically after a short typing delay. [Catalog lookup](STEP3-6.md#deliverables)
- Prompt for an item name when the search is blank or whitespace. Skip item lookup and statistics in this state, even when a faction or sort order is selected.
- Pass the name search to `IItemLookupService`. When the selected faction has saved auctions, request summaries from `IArbitrageAnalyticsService` in one batch using the faction and the matching catalog item IDs. Join summaries to the lookup results by item ID and keep matching catalog rows with no auction data. Show unavailable values in their auction-statistics cells.
- Use a compact vanilla CSS table with tabular numbers. Show the item's name and subtype, current minimum unit price, current units available, P5 low and high, and spread percentage. Render copper amounts with `WowMoney` and style the spread badge green at `15%` and above.
- Display the catalog name and the subclass label when available.
- Let users sort by spread or available supply. Provide a no-results state when a nonblank search matches zero items.
- Make each row open `/item/{ItemId}` with the selected faction carried in the link. Provide a keyboard-accessible item link.

### `Components/Pages/ItemAnalytics.razor`

- Add the Interactive Server route `/item/{ItemId:int}`. Resolve `ItemId` from the current catalog and return `404` if the ID is absent. Show the selected faction, catalog name, labels, and the generated `https://www.wowhead.com/forever/item={ItemId}` link. Keep item details visible when the requested faction has no auction data and show an empty state for its analytics.
- Support direct links to the route. A sole available faction for the item can be selected automatically. When several are available and the link supplies none, let the user choose a faction.

### Per-file upload refresh

- After each file finishes, refresh the upload page's recent history and the visible shared latest-scan badge as applicable. On the dashboard, refresh the KPI cards, available factions, and screener rows for the selected faction and name search. Keep the user's faction, search, and sort selections through the refresh.
- Include recorded failed attempts in upload history and the imported-scans KPI when that file finishes. Show updates between files in a batch.

## Acceptance Checks

- Extend the existing HTTP tests with an empty dashboard, an auction item whose ID is absent from the catalog, a catalog item with an auction in the selected faction, and a catalog-only item. Verify that name searches include matching catalog rows even before the first scan. Verify that the uncatalogued item is absent from dashboard results and that opening its detail URL returns `404`. Verify that catalog-only items display their names on the dashboard and item page, that their links work, and that their item page shows an auction-data empty state and a Wowhead link generated from the item ID. [Existing HTTP tests](../AutoTest/AuctionPageHttpTests.cs) · [HTTP and SQLite test setup](CONTEXT.md#integration-tests)
- In a browser, verify that the dashboard starts on Alliance even when only another faction has saved auctions. Verify switching factions, live name search, both sort options, and badge styling at 15% and just below it.
- Open the same item from two different factions and confirm the correct faction reaches the detail page.
- Upload a batch and verify that the dashboard's KPIs, faction choices, screener rows, and shared latest-scan badge reflect each completed import as applicable, with the uploader available and the user's selections preserved. On `/upload`, verify that recorded attempts appear in recent history as each file finishes.
