# Step 3 — Statistical Arbitrage Analytics

## Goal

Use imported auction scans to help users find items with price swings and see how much supply is available at each price. The dashboard at `/` gains a faction-aware screener alongside the existing uploader and KPI cards. The item page at `/item/{ItemId:int}` compares typical listed prices and listed supply by local hour on a shared price axis and shows depth from the latest eligible scan for the selected faction and item.

## Milestones

Complete the milestones in order. Each file contains its implementation details and acceptance checks. Where a behavior is still open, the milestone records it under **Review Decisions**.

| Milestone | Deliverable |
| --- | --- |
| [3.1 Snapshot and UTC slot statistics](STEP3-1.md) | Calculate quantity-weighted prices and aggregate snapshots over intervals with UTC start and end times. |
| [3.2 SQLite cache schema](STEP3-2.md) | Add separate SQLite tables for whole-slot statistics and screener summaries. |
| [3.3 Cache invalidation and materialization](STEP3-3.md) | Purge stale rows on import and save requested statistics on demand. |
| [3.4 Item lookup and screener analytics](STEP3-4.md) | Find items by name or WoW category, then fetch price, supply, and spread by item ID. |
| [3.5 Shared WoW currency display](STEP3-5.md) | Format signed copper amounts with the reusable `WowMoney` component. |
| [3.6 Import the WoW item database](STEP3-6.md) | Refresh the item catalog on demand, keep the latest import record, and use catalog metadata for name, class, and subclass lookup. |
| [3.7 Dashboard screener and item route](STEP3-7.md) | Add filters and sorting, and carry the selected faction to the item page. |
| [3.8 Latest-scan liquidity](STEP3-8.md) | Show price levels, cumulative supply, and the buyout cost to reach each level. |
| [3.9 Browser timezone and controls](STEP3-9.md) | Convert local calendar boundaries into UTC intervals and apply lookback and day-split controls. |
| [3.10 Intraday prices and listed supply](STEP3-10.md) | Overlay local hourly P5 and median listed prices on a heatmap of average listed units by hour and price band. |

## Shared Conventions

- **Scan data.** Scope analytics to the selected faction. Each imported file contributes a snapshot for each item with eligible listings. Place snapshots in the time series using the file's UTC scan time, which is stored as `ImportedFile.LatestScannedAt` and copied to `AuctionEntry.LastScannedTimestamp`. [Snapshot statistics](STEP3-1.md)
- **Item lookup.** Use the current item catalog for name, class, and subclass searches and display. Include matching catalog items without auction entries. Use their item IDs to retrieve auction data for the selected faction. [WoW item database](STEP3-6.md)
- **Prices and supply.** Use `decimal` copper amounts for calculations and whole copper at storage and display boundaries. Include listings with positive buyouts and quantities. Calculate unit prices as `BuyoutPrice / Quantity`, where `Quantity` is the number of units in a stack. The screener spread uses the quantity-weighted fifth percentile (`P5UnitPrice`) as a measure of low-end listed prices. The hourly chart shows P5 and median listed prices together with listed quantities by price band. [Copper amounts](CONTEXT.md#copper-amounts)
- **Time and lookback.** Analytics support 7 days, 30 days, and all time (`0`). Build dated slots from local start and end times in the Blazor presentation layer. Assign weekday and weekend groups using the local dates and convert each boundary to UTC for analytics and caching. Use a labeled UTC fallback. [Timezone rules](CONTEXT.md#4-timezone--timestamp-handling-rule)
- **Data access and caching.** Use `IDbContextFactory<AppDbContext>` for analytics data access. Save whole-slot statistics in `ItemTimeSlotStatCache` and screener summaries in `ScreenerSlotStatCache`. Each table is keyed by faction, item, and exact UTC bounds. Apply the same whole-slot statistics for any duration. Calculate the screener's spread from unrounded hourly prices before storing the whole-copper extrema and spread percentage. Purge affected entries when imports change their observations, including late-arriving and newer observations. Apply the cache migrations through startup under the existing [database replacement policy](CONTEXT.md#database-replacement-policy).
- **Currency display.** Use `WowMoney` to show amounts throughout the UI in gold (`g`), silver (`s`), and copper (`c`). One silver equals 100 copper, and one gold equals 100 silver (10,000 copper). An amount of 12,345 copper displays as `1g 23s 45c`. [Step 3.5](STEP3-5.md)
- **Presentation.** Use Interactive Server for the screener and item page, vanilla CSS with tabular figures for numeric data, and inline SVG for the chart. Preserve the dashboard uploader and per-file KPI refresh. [Step 2.5](STEP2-5.md)

## Out of Scope

- Cache pre-warming at startup, during or after imports, or through background jobs
- Trade ledgers, inventory tracking, and records of realized profit
- External charting libraries

## Verification and State Tracking

- Use small synthetic scans with hand-calculated results. Use xUnit for calculations, migrated SQLite for persistence, and the existing HTTP test host for pages backed by the database. Use browser checks for Interactive Server controls, timezone detection, navigation, and chart tooltips. [Integration test conventions](CONTEXT.md#integration-tests) · [Existing HTTP tests](../AutoTest/AuctionPageHttpTests.cs)
- For the final walkthrough, import synthetic scans, filter the dashboard to an item, open it in the selected faction, and check its hourly price lines, listed-supply heatmap, and latest-scan depth. Import a scan with only other items and verify that the selected item's cache is reused. Import a late snapshot within the lookback and then a newer observation for the same item and faction. After each import, verify that stale entries are purged and the next request rebuilds the requested statistics.
- After implementing and verifying each milestone, record what was delivered in `STATE.md`. Report the migration command with the schema milestone and record the completed routes, services, and tests as they are added. [Project state](STATE.md)
