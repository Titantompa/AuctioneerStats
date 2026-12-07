# Step 3.8 — Show Liquidity from the Latest Item Scan

## Goal

Show how many units are available at successive price levels and what it costs to buy through each level on the item page from [Step 3.7](STEP3-7.md). [Step 3](STEP3.md)

## Deliverables

### `GetLiquidityDepthAsync`

- Add `GetLiquidityDepthAsync` to `IArbitrageAnalyticsService` and implement it in `ArbitrageAnalyticsService`. Select the latest imported snapshot by the file's UTC scan time (`AuctionEntry.LastScannedTimestamp`) for the selected `(FactionId, ItemId)` and apply the listing and unit-price rules from [Step 3.1](STEP3-1.md).
- Group by unrounded decimal unit price through 25 distinct prices. Compact more than 25 prices into ascending price brackets, preserving counts and cost totals. Convert prices to whole copper for display.
- Return `UnitPrice`, `AuctionCount`, `UnitsAtLevel`, `CumulativeUnits`, `CumulativeCostCopper`, and `PercentOfTotalSupply` for each level. The percentage is the cumulative units divided by the total listed units for the snapshot.

### `Components/Pages/ItemAnalytics.razor`

- Render a horizontal depth bar visualization and a table in ascending price order. Show the unit price, stacks and units, cumulative units and supply percentage, and cumulative buyout cost. Use `WowMoney` for copper amounts.
- Show an empty state when the selected latest snapshot has no eligible listings. Keep the panel tied to the latest snapshot when the price-history lookback changes in [Step 3.9](STEP3-9.md).

## Acceptance Checks

- Seed two snapshots for the same item and rows for another faction. In the selected latest snapshot, use stacks of one unit at 10 copper, two units at 10 copper each, and two units at 20 copper each. Verify two price levels, cumulative units of 3 and 5, costs of 30 and 70 copper, and cumulative supply of 60% and 100%.
- Test exactly 25 and 26 distinct prices. Verify the threshold, ascending order, and that compaction preserves total stacks, units, and final cost. Cover a snapshot with no eligible listings.
- Issue an HTTP request to the populated item route and check the displayed depth data. In a browser, verify that the bars align with the table's cumulative supply values.

## Review Decisions

- Specify how to form and label compacted brackets, including which price to show for a bracket with multiple levels.
- Confirm whether cumulative buyout cost should sum the original stack buyouts. This preserves the actual cost when a normalized unit price is rounded.
