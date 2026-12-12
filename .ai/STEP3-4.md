# Step 3.4 — Item Lookup and Screener Analytics

## Goal

Implement the `ItemLookupService`, with which the dashboard can find items by name or WoW category, then retrieve current supply and P5 spread for the matching item IDs. [Step 3](STEP3.md)

## Deliverables

### Item Lookup

- Define `IItemLookupService` and implement it in `Services/ItemLookupService.cs`. Inject `IDbContextFactory<AppDbContext>` and register the interface as scoped in `Program.cs`.
- Identify the selected auction house by `(Region, HouseId)`. Search `BattleNetItem` in the `static-forever-{region}` namespace and `en_GB` locale. Include an item only when a retained `CommoditySnapshot` in that house has a `CommodityObservation` for its `ItemId`.
- Match an optional case-insensitive literal substring of `BattleNetItem.Name` and optional numeric `ClassId` and `SubclassId`. Combine supplied filters. Require the parent class whenever a subclass is specified.
- Return one match per item ID with its current `BattleNetItem` name, class ID, and subclass ID. Omit observed items until their matching metadata is available.

### Item Analytics

- Add two `GetItemStatsAsync` overloads to `IArbitrageAnalyticsService` and implement them in `ArbitrageAnalyticsService`. Both accept `region` and `houseId` and support cancellation. One accepts a single item ID and the other accepts a list of item IDs.
- For each requested item with an eligible snapshot in the selected auction house, return its ID, the latest eligible snapshot's minimum unit price in decimal copper, and `TotalUnitsAvailable`. Order snapshots by `UpstreamSnapshotUtc ?? DownloadedUtc`, with the highest `CommoditySnapshot.Id` winning ties. A newer snapshot that omits the item or has no eligible observations for it leaves its last observed price and supply available. Use the eligibility and unit-price rules from Step 3.1. [Snapshot statistics](STEP3-1.md)
- Include the screener summary for each returned item. Reuse Step 3.3's cache behavior and default to a 7-day UTC lookback anchored and aligned to that item's latest eligible snapshot. The `ScreenerSlotStatCache` key includes region, house ID, item ID, and the resolved UTC bounds. On a cache miss, calculate the lowest and highest hourly `P5UnitPrice` and compute `(high - low) / low × 100` from the unrounded decimal prices. Store the extrema as whole copper and the spread as a decimal percentage. A window without observations has no cache entry. A zero trough leaves the stored percentage null. [UTC cache](STEP3-3.md)

## SQLite Integration Tests

- Resolve the item lookup service through its interface. Seed regional `BattleNetItem` rows and observations across auction houses. Reuse a subclass ID in different classes. Verify case-insensitive literal substring matching, class and subclass filters, rejection of a subclass without a class, combined filters, one match per item ID across multiple observations, and empty results. Verify that lookup omits items observed only in another house, catalog items without snapshot observations, and observed items without metadata in the selected region and locale.
- Resolve the analytics service through its interface. Verify that single-item and batch calls agree for the same auction house and item, that the batch returns only requested items with eligible observations in the selected house, and that an empty list returns no results.
- Verify that supply sums units in the item's latest eligible snapshot and that the minimum is a unit price. Verify that a newer snapshot without eligible observations leaves the price and supply unchanged and that the higher snapshot ID wins a tie on resolved UTC time.
- Use hourly P5 values of 100 and 120 copper to verify both extrema and a 20% spread. Test a single positive hour, an empty result, and fractional hourly P5 values of 1.25 and 2.50 copper calculated from weighted snapshot prices above or equal to one copper. Verify that both the first request and a cache hit return extrema of 2 and 3 copper and a spread of 100% for the fractional case.
