# Step 3.6 — Render the Dashboard Screener and Item Route

## Goal

Make the screener from [Step 3.4](STEP3-4.md) usable on the dashboard and let users open the selected item's analytics page in the same faction. Use the price display from [Step 3.5](STEP3-5.md). [Step 3](STEP3.md)

## Deliverables

### `Components/Pages/Home.razor`

- Preserve the upload area, three KPI cards, and per-file KPI refresh from [Step 2.5](STEP2-5.md). Show the Interactive Server screener when there are saved auctions.
- Populate the faction selector from factions with saved auctions and auto-select a single faction. Add partial name search and quick filters for `All`, `Trade Goods`, `Consumable`, and `Gem` using the stored numeric WoW class IDs.
- Pass the faction and active filters to `IItemLookupService`. Send the matching item IDs and faction ID to `IArbitrageAnalyticsService` in one batch, then match each summary to its display metadata by item ID.
- Use a compact vanilla CSS table with tabular numbers. Show the item's name and subtype, current minimum unit price, current units available, P5 low and high, and spread percentage. Render copper amounts with `WowMoney` and style the spread badge green at `15%` and above.
- Let users sort by spread or available supply. Provide a no-results state when the active filters match zero items.
- Make each row open `/item/{ItemId}` with the selected faction carried in the link. Provide a keyboard-accessible item link.

### `Components/Pages/ItemAnalytics.razor`

- Add the Interactive Server route `/item/{ItemId:int}`. Resolve the item and faction, display them in the header, and provide a clear empty state when the requested pair is unavailable.
- Support direct links to the route. A sole available faction for the item can be selected automatically. When several are available and the link supplies none, let the user choose a faction.

## Acceptance Checks

- Extend [the existing HTTP tests](../AutoTest/AuctionPageHttpTests.cs) with an empty dashboard, a populated screener, and valid and unavailable item/faction pairs. Use the [HTTP and SQLite test setup](CONTEXT.md#integration-tests).
- In a browser, verify automatic single-faction selection, switching factions, category and name filters, both sort options, and badge styling at 15% and just below it.
- Open the same item from two different factions and confirm the correct faction reaches the detail page. Check that the uploader and KPIs remain available through an import.
