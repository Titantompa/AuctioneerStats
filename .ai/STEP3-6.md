# Step 3.6 — Render the Dashboard Screener and Item Route

## Goal

Make the screener from [Step 3.4](STEP3-4.md) usable on the dashboard and let users open the selected item's analytics page in the same auction house. Use the price display from [Step 3.5](STEP3-5.md). [Step 3](STEP3.md)

## Deliverables

### `Components/Pages/Home.razor`

- Preserve the three KPI cards from [Step 2](STEP2.md). Show the Interactive Server screener when auction snapshots are available.
- Start each dashboard visit with the Alliance auction house selected when available. Offer other auction houses with saved snapshots. If the selected house has no snapshots, show its empty state and let the user switch to a house with data.
- Search by partial `BattleNetItem.Name` and refresh results automatically after a short typing delay. [Item lookup](STEP3-4.md#item-lookup)
- Prompt for an item name when the search is blank or whitespace. Skip item lookup and statistics in this state, even when an auction house or sort order is selected.
- Pass the name search and selected auction house to `IItemLookupService`. Request summaries from `IArbitrageAnalyticsService` in one batch using `(Region, HouseId)` and the matched item IDs. Join summaries to lookup results by item ID and show unavailable values for an observed item whose snapshots yield no eligible statistics.
- Use a compact vanilla CSS table with tabular numbers. Show the item's name and subtype, current minimum unit price, current units available, P5 low and high, and spread percentage. Render copper amounts with `WowMoney` and style the spread badge green at `15%` and above.
- Display the catalog name and the subclass label when available.
- Let users sort by spread or available supply. Provide a no-results state when a nonblank search matches zero items.
- Make each row open `/item/{ItemId}` with the selected region and house ID carried in the link. Provide a keyboard-accessible item link.

### `Components/Pages/ItemAnalytics.razor`

- Add the Interactive Server route `/item/{ItemId:int}`. Resolve metadata from `BattleNetItem` and return `404` when the item lacks matching metadata or retained commodity observations in the requested region. Show the selected auction house, item name, labels, and the generated `https://www.wowhead.com/forever/item={ItemId}` link. For a known item, show an analytics empty state when the requested house yields no eligible statistics.
- Support direct links to the route. A sole available auction house for the item can be selected automatically. When several are available and the link supplies none, let the user choose an auction house.

## Acceptance Checks

- Extend the existing dashboard HTTP tests with an empty dashboard, an observed item missing metadata, a catalog item observed in the selected auction house, a catalog item observed only in another house, and a catalog item without snapshots. Verify that only the catalog item observed in the selected house appears in that house's search. Verify that detail links for items without matching metadata or snapshot history return `404` and that the observed item's detail page shows its generated Wowhead link. [Existing dashboard tests](../AutoTest/DashboardHttpTests.cs) · [HTTP and SQLite test setup](CONTEXT.md#integration-tests)
- In a browser, verify that the dashboard starts on Alliance when available. Verify switching auction houses, live name search, both sort options, and badge styling at 15% and just below it.
- Open the same item from two different auction houses and confirm the correct region and house ID reach the detail page.
- After a Battle.net import, reload the dashboard and verify that the KPIs, screener rows, and shared import badge reflect the persisted data.
