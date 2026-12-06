# Step 3 — Statistical Arbitrage Analytics

## Goal

Use imported auction scans to help users find items with price swings and see how much supply is available at each price. The dashboard at `/` gains a faction-aware screener alongside the existing uploader and KPI cards. The item page at `/item/{ItemId:int}` shows hourly clearing prices in the browser's timezone and liquidity from the latest scan for the selected faction and item.

## Milestones

Complete the milestones in order. Each file contains its implementation details and acceptance checks. Where a behavior is still open, the milestone records it under **Review Decisions**.

| Milestone | Deliverable |
| --- | --- |
| [3.1 Snapshot and UTC slot statistics](STEP3-1.md) | Calculate quantity-weighted prices and roll scan statistics into UTC weekday/hour slots. |
| [3.2 SQLite cache schema](STEP3-2.md) | Add the hourly cache table, unique key, and `AddItemHourlyStatCache` migration. |
| [3.3 Lazy cache materialization](STEP3-3.md) | Build and refresh UTC grids on demand for each faction, item, and lookback. |
| [3.4 Item lookup and screener analytics](STEP3-4.md) | Find items by name or WoW category, then fetch price, supply, and spread by item ID. |
| [3.5 Shared WoW currency display](STEP3-5.md) | Format signed copper amounts with the reusable `WowMoney` component. |
| [3.6 Dashboard screener and item route](STEP3-6.md) | Add filters and sorting, and carry the selected faction to the item page. |
| [3.7 Latest-scan liquidity](STEP3-7.md) | Show price levels, cumulative supply, and the buyout cost to reach each level. |
| [3.8 Browser timezone and controls](STEP3-8.md) | Project UTC slots into local hours and apply lookback and day-split controls. |
| [3.9 Local price chart and buy/sell estimates](STEP3-9.md) | Chart local hourly P5 and show estimated per-unit profit after the auction-house cut. |

## Shared Conventions

- **Scan data.** Scope analytics to the selected faction. Use `LastScannedTimestamp` to identify snapshots and keep the stored numeric WoW class and subclass IDs for filtering and display.
- **Prices and supply.** Store monetary amounts as integer copper and use copper as the base unit for analytics. Include listings with positive buyouts and quantities. Calculate unit prices as `BuyoutPrice / Quantity`, where `Quantity` is the number of units in a stack. The screener spread, hourly chart, and buy/sell estimates all use the quantity-weighted fifth percentile (`P5UnitPrice`) as the clearing price. Round fractional monetary results away from zero when converting them to whole copper. [Copper amounts](CONTEXT.md#copper-amounts)
- **Time and lookback.** Store timestamps and hourly cache keys in UTC. Analytics support 7 days, 30 days, and all time (`0`). Convert to the browser timezone in the Blazor presentation layer before assigning local weekday and weekend groups, with a labeled UTC fallback. [Timezone rules](CONTEXT.md#4-timezone--timestamp-handling-rule)
- **Data access and caching.** Use `IDbContextFactory<AppDbContext>` for analytics data access. Materialize SQLite cache rows only on demand, keyed by faction, item, and lookback. A grid stays current until a later auction observation is available for its faction and item. Check the newest per-auction `ScannedTimestamp` for that pair against the version captured when the grid was materialized. Apply the cache migration through startup under the existing [database replacement policy](CONTEXT.md#database-replacement-policy).
- **Currency display.** Use `WowMoney` to show amounts throughout the UI in gold (`g`), silver (`s`), and copper (`c`). One silver equals 100 copper, and one gold equals 100 silver (10,000 copper). An amount of 12,345 copper displays as `1g 23s 45c`. [Step 3.5](STEP3-5.md)
- **Presentation.** Use Interactive Server for the screener and item page, vanilla CSS with tabular figures for numeric data, and inline SVG for the chart. Preserve the dashboard uploader and per-file KPI refresh. [Step 2.5](STEP2-5.md)

## Out of Scope

- Cache pre-warming at startup, during or after imports, or through background jobs
- Trade ledgers, inventory tracking, and records of realized profit
- External charting libraries

## Verification and State Tracking

- Use small synthetic scans with hand-calculated results. Use xUnit for calculations, migrated SQLite for persistence, and the existing HTTP test host for pages backed by the database. Use browser checks for Interactive Server controls, timezone detection, navigation, and chart tooltips. [Integration test conventions](CONTEXT.md#integration-tests) · [Existing HTTP tests](../AutoTest/AuctionPageHttpTests.cs)
- For the final walkthrough, import synthetic scans, filter the dashboard to an item, open it in the selected faction, and check its local price chart and latest-scan liquidity. Import a scan with only other items and verify that the selected item's grid is reused. Then import a later auction observation for the selected item in the same faction and verify that the next request refreshes that grid.
- After implementing and verifying each milestone, record what was delivered in `STATE.md`. Report the migration command with the schema milestone and record the completed routes, services, and tests as they are added. [Project state](STATE.md)
