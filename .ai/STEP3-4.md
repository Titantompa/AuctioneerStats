# Step 3.4 — Item Lookup and Screener Analytics

## Goal

Let the dashboard find items by name or WoW category, then retrieve current supply and P5 spread for the matching item IDs. [Step 3](STEP3.md)

## Deliverables

### Item Lookup

- Define `IItemLookupService` and implement it in `Services/ItemLookupService.cs`. Inject `IDbContextFactory<AppDbContext>` and register the interface as scoped in `Program.cs`.
- Use the existing `AuctionEntry` data to look up items in the selected faction by optional partial `ItemName`, numeric WoW class (`ItemType`), and subclass (`ItemSubType`) within its parent class. The filters can be combined.
- Return one match per item ID, with its name, class, and subclass for display.

### Item Analytics

- Add two `GetItemStatsAsync` overloads to `IArbitrageAnalyticsService` and implement them in `ArbitrageAnalyticsService`. One accepts a faction ID and one item ID. The other accepts a faction ID and a list of item IDs. Both support cancellation.
- For each requested item in the faction, return its ID, latest snapshot minimum unit price, and `TotalUnitsAvailable`. Use the eligibility and unit-price rules from Step 3.1. [Snapshot statistics](STEP3-1.md)
- Read the screener summary from `ScreenerSlotStatCache` for the requested faction, item, and UTC lookback bounds. To calculate a missing summary, find the lowest and highest hourly `P5UnitPrice` using unrounded decimal prices and calculate spread as `(high - low) / low × 100`. Save the extrema as whole copper and the spread as a decimal percentage. A window without observations has no cache entry. A zero trough leaves the stored percentage null. [UTC cache](STEP3-3.md)

## SQLite Integration Tests

- Resolve the item lookup service through its interface. Seed items in two factions and reuse a subclass ID in different classes. Verify partial names, class filters, subclass filters within the selected class, combined filters, distinct item IDs, and empty results.
- Resolve the analytics service through its interface. Verify that single-item and batch calls agree for the same faction and item, that the batch returns only requested items in the selected faction, and that an empty list returns no results.
- Verify that supply sums units in the selected latest snapshot and that the minimum is a unit price. Exercise an item missing from the faction's latest scan according to the agreed snapshot rule.
- Use known P5 slots of 100 and 120 copper to verify both extremes and a 20% spread. Test a single positive slot, an empty result, and fractional P5 values of 0.25 and 0.50 copper. Verify that both the first request and a cache hit return extrema of 1 copper and a spread of 100% for the fractional case.

## Review Decisions

- Choose the screener's default lookback and whether current price and supply come from the latest scan for each item or from the faction's latest scan. Specify how the latter choice displays items absent from that scan.
