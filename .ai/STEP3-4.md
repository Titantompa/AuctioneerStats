# Step 3.4 — Item Lookup and Screener Analytics

## Goal

Let the dashboard find items by name or WoW category, then retrieve current supply and P5 spread for the matching item IDs. [Step 3](STEP3.md)

## Deliverables

### Item Lookup

- Define `IItemLookupService` and implement it in `Services/ItemLookupService.cs`. Inject `IDbContextFactory<AppDbContext>` and register the interface as scoped in `Program.cs`.
- Use the existing `AuctionEntry` data to look up items in the selected faction by an optional case-insensitive literal substring of `ItemName` and optional numeric WoW class (`ItemType`) and subclass (`ItemSubType`) IDs. Combine supplied filters. Require the parent class whenever a subclass is specified.
- Return one match per item ID, with its name, class, and subclass for display. If historical metadata differs, return the most recently observed metadata that matches the filters.
- Step 3.6 extends this lookup to use the imported item catalog for name, class, and subclass filters and to include catalog items without auction entries. [WoW item database](STEP3-6.md)

### Item Analytics

- Add two `GetItemStatsAsync` overloads to `IArbitrageAnalyticsService` and implement them in `ArbitrageAnalyticsService`. One accepts a faction ID and one item ID. The other accepts a faction ID and a list of item IDs. Both support cancellation.
- For each requested item with an eligible snapshot in the selected faction, return its ID, latest eligible snapshot's minimum unit price in decimal copper, and `TotalUnitsAvailable`. A newer scan that omits the item or has no eligible listings for it leaves its last observed price and supply available. When eligible snapshots share a scan time, use the one with the highest `ImportedFileId` for current price and supply. Use the eligibility and unit-price rules from Step 3.1. [Snapshot statistics](STEP3-1.md)
- Include the screener summary for each returned item. Default to a 7-day UTC lookback anchored and aligned to that item's latest eligible snapshot as defined in Step 3.3. Read `ScreenerSlotStatCache` for the faction, item, and resolved UTC bounds. To calculate a missing summary, find the lowest and highest hourly `P5UnitPrice` using unrounded decimal prices and calculate spread as `(high - low) / low × 100`. Save the extrema as whole copper and the spread as a decimal percentage. A window without observations has no cache entry. A zero trough leaves the stored percentage null. [UTC cache](STEP3-3.md)

## SQLite Integration Tests

- Resolve the item lookup service through its interface. Seed items in two factions and reuse a subclass ID in different classes. Verify case-insensitive substring matching, class filters, subclass filters within the selected class, rejection of a subclass without a class, combined filters, distinct item IDs, and empty results.
- Resolve the analytics service through its interface. Verify that single-item and batch calls agree for the same faction and item, that the batch returns only requested items in the selected faction, and that an empty list returns no results.
- Verify that supply sums units in the item's latest eligible snapshot and that the minimum is a unit price. Verify that a newer scan without eligible listings for that item leaves its current price and supply unchanged.
- Use known P5 slots of 100 and 120 copper to verify both extremes and a 20% spread. Test a single positive slot, an empty result, and fractional P5 values of 0.25 and 0.50 copper. Verify that both the first request and a cache hit return extrema of 1 copper and a spread of 100% for the fractional case.
