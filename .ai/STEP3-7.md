# Step 3.7 — Show Liquidity from the Latest Item Snapshot

## Goal

Show how many units are available at successive price levels and what it costs to buy through each level on the item page from [Step 3.6](STEP3-6.md). [Step 3](STEP3.md)

## Deliverables

### `GetLiquidityDepthAsync`

- Add `GetLiquidityDepthAsync` to `IArbitrageAnalyticsService` and implement it in `ArbitrageAnalyticsService`. For `(Region, HouseId, ItemId)`, select the latest `CommoditySnapshot` with eligible observations using [Step 3.1](STEP3-1.md). Order by `UpstreamSnapshotUtc ?? DownloadedUtc`, with the highest snapshot ID breaking ties. Newer snapshots without eligible observations leave the last observed depth available. Use the existing aggregated `Quantity` and integer `UnitPriceCopper` values.
- Read the maximum number of levels from `LiquidityDepth:MaxLevels` in `appsettings.json`. The setting must be a positive integer and defaults to 25. Up to that many distinct unit prices, return one level per price in ascending order. Above the limit, calculate P5 and P95 using the quantity-weighted rank rule from Step 3.1. Use the lowest observed price strictly above P5 as the lower bound and the highest observed price strictly below P95 as the upper bound. If either bound is missing or the lower bound meets or exceeds the upper bound, use the full observed price range.
- Divide the resulting range into as many equal-width price brackets as the configured maximum. For bracket assignment, clamp prices below the lower bound to that bound and prices above the upper bound to that bound. Assign an internal boundary price to the higher bracket and include the upper bound in the final bracket. Return occupied brackets in ascending order. Include each observation's original quantity and cost, even when folded into an end bracket.
- Return `UnitPrice`, `UnitsAtLevel`, `CumulativeUnits`, `CumulativeCostCopper`, and `PercentOfTotalSupply` for each level. For a bracket, also return its lowest original unit price and use its highest original unit price as `UnitPrice`. Calculate cumulative cost by summing `UnitPriceCopper × Quantity` through the level. The percentage is the cumulative units divided by the total listed units for the snapshot. Keep bracket calculations unrounded.

### `Components/Pages/ItemAnalytics.razor`

- Render a table in ascending price order. Show the unit price or the range of original unit prices in a bracket, units, cumulative units, and cumulative buyout cost. In the Units column, show a horizontal bar beside the unit count. Its width represents the units in that level or bracket divided by the total listed units in the snapshot. Use `WowMoney` for copper amounts.
- Show an empty state when no imported snapshot contains eligible listings for the selected region, house and item. Keep the panel tied to the most recent snapshot with eligible listings when the price-history lookback changes in [Step 3.8](STEP3-8.md).

## Acceptance Checks

- Seed two snapshots for the same item and rows for another house. In the selected latest snapshot, use three units at 10 copper each and two units at 20 copper each. Verify two price levels, cumulative units of 3 and 5, costs of 30 and 70 copper, and cumulative supply of 60% and 100%.
- Verify that a newer snapshot that omits the item or has only ineligible listings leaves the preceding depth available. Verify the tie-break for matching snapshot times and the empty state when no eligible snapshot exists.
- Test exactly 25 and 26 distinct prices. Verify the threshold, ascending order, equal bracket widths, assignment at internal boundaries, and that compaction preserves total units and final cost. Include unequal quantities that distinguish the weighted P5 and P95 from percentiles based on distinct prices. Verify outlier assignment at both ends and fallback when the bounds meet, cross, or cannot be found.
- Override the maximum to one and verify that the item route shows a single price bracket with the same total units and cost.
- Issue an HTTP request to the populated item route and check the displayed depth data. Verify that the two bars appear in the Units column with widths of 60% and 40% for the three-unit and two-unit levels. In a browser, verify that the bars share a common scale and sit beside the corresponding unit counts.
