# Step 5.2 — Crafting Conversion Explorer

## Goal

Browse the imported profession catalog by auction house and show **Cost → Reward → Profit** per craft, with the percentage increase or decrease from cost to net reward when all required items have prices. Calculate estimates when the user expands a skill tier. [Step 5 shared conventions](STEP5.md#shared-conventions)

## Deliverables

### Crafting Explorer

- Add **Crafting** to the main navigation and build the protected `/crafting` route. Use an Interactive Server component for the market selector and expandable branches. Reuse the item screener's `(Region, HouseId)` selection, house ordering, and `region` and `houseId` query parameters.
- Show professions, imported skill tiers, and recipes as an expandable tree. Start with the branches collapsed. At each level, order siblings by name, then ID. Show each recipe once per tier membership. Expanding a recipe reveals its ingredients and outputs in catalog order, with the supplied fixed quantities or ranges.
- Read the crafting catalog from the selected region's `static-forever-{region}` namespace and `en_GB` locale. Show recipes with a complete imported definition under Step 5.1, including at least one ingredient, when at least one ingredient or output has retained commodity observations in the selected house. Keep recipes with partial price coverage browsable and show **Price data incomplete** in place of their estimate. Show an empty state when the selected market has no matching recipes. [Recipe import rules](STEP5-1.md#profession-and-recipe-discovery)
- Reuse `WowItemBadge` for ingredient and output names and icons when regional metadata exists. Fall back to `Item {id}` when it is missing. Link eligible items using the current region and house ID. [Step 4 item visibility](STEP4.md#item-visibility-and-reference-data)

### On-Demand Pricing

- Initial rendering and profession expansion may read catalog and observation availability data. Start item analytics only when a skill tier is expanded. Batch the distinct ingredient and output item IDs from the visible recipes in that tier. Reuse each returned item price across the tier, including when a recipe uses the same item more than once. Opening a recipe uses the loaded tier results.
- Use each item's existing screener lookback for the selected house. Anchor its seven-day UTC window to its latest eligible snapshot, align the end to the next UTC midnight, and include both endpoints. Use the same eligible observations and hourly P5 series as the item screener. [Item analytics](STEP3-4.md#item-analytics) · [Lookback windows](STEP3-3.md#lookback-windows)
- Sort the available hourly P5 values by price and take the median. Each hour with data contributes one value. For an even count, use the arithmetic mean of the two middle hours. An item without eligible observations has no price. The item screener's low, high, and spread continue to use their existing calculations.
- Store the representative unit price in whole copper alongside the existing screener statistics under the same cache key. Add the field through an in-place migration. Populate it on cache misses and fill missing medians in existing rows when requested by an expanded tier. Reuse the existing import and expiry invalidation rules, and coordinate updates through the existing cache transaction path. Recipe totals are calculated from the returned item prices.
- Show a loading state inside the expanded tier and allow a failed load to be retried there. Discard results from superseded requests. Reset the tree on market change and request prices for the new market only as its tiers are opened. Reopening a tier resolves the current item windows through the analytics service so imports and expiry can affect the result.

### Per-Craft Estimate

- **Cost** is the sum of ingredient quantities multiplied by their unit prices. **Reward** is the sum of output quantities multiplied by their unit prices, after the 5% auction house cut used in [Step 5.3](STEP5-3.md). **Profit** is reward minus cost. **Change from cost** is `(Reward - Cost) / Cost × 100`. The required ingredients and their positive quantities and prices make cost positive for a fully priced recipe. Show a signed percentage to one decimal place for an increase or decrease, and show `0.0%` at break-even.
- Use the imported fixed quantity or the midpoint of the imported range. Identify midpoint-based estimates in the UI and show the original ranges in the recipe details. When faction-specific outputs are present, they replace the generic output in the estimates. Show each faction-specific alternative as a separately labeled estimate using the same inputs and that alternative's outputs. Each estimate requires prices for every ingredient and the applicable outputs.
- Include break-even and loss estimates when prices are available. Estimates use auction observation prices and the stated cut. Vendor prices and auction deposits are outside this calculation.
- Use `decimal` for the recipe arithmetic and round the final money amounts for `WowMoney` per the shared copper convention. Calculate profit and percentage change before display rounding. Identify the pricing basis as **7-day median of hourly P5**. [Copper amounts](CONTEXT.md#copper-amounts)

## Acceptance Checks

- With the authenticated integration test host and migrated SQLite, verify the navigation link, regional catalog and house isolation, recipe membership, quantity display, metadata fallbacks, and market-preserving links. Verify that a recipe with only partial coverage remains browsable and that a recipe with observations only in another house is omitted.
- Verify that visiting `/crafting` and expanding a profession leave the item analytics caches untouched. Open one tier and verify that analytics requests contain only its distinct recipe item IDs. Check that pricing a recipe shared by multiple tiers reuses the relevant item cache rows and that switching houses discards an outstanding result for the former house.
- Verify the representative price with odd and even numbers of observed hours, including gaps and fractional hourly P5 values. Cover item-specific UTC bounds, first calculation and cache hits, an existing cache row without a median, and recalculation after an import or expiry invalidates the row. Verify that the screener still returns the same low, high, and spread.
- With two units of an ingredient priced at 100 copper per unit and one output unit priced at 300 copper, verify cost 200, reward 285, profit 85, and a displayed change of `+42.5%`. With the same cost and an output unit priced at 180 copper, verify reward 171, profit −29, and a change of `−14.5%`. Cover break-even, multiple ingredient rows, ranged quantities, faction alternatives replacing a generic output, and missing input or output prices.
- In a browser test, verify that opening a tier triggers its estimates, opening a recipe reveals its item rows, and reopening a tier after switching auction houses uses the newly selected market. [Integration test conventions](CONTEXT.md#integration-tests)

## Implementation Handoff

- Add recipe detail links when [Step 5.3](STEP5-3.md) introduces the detail route. That milestone also introduces the recipe profit cache and hourly analysis.
- Update [STATE.md](STATE.md) after implementing and verifying Step 5.2. Complete Step 5.1 before implementing this milestone.
