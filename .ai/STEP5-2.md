# Step 5.2 — Crafting Conversion Explorer

## Goal

Browse fully priced recipes by auction house and show per-craft cost, net revenue, profit, and ROI alongside average listed output volume per scan. Calculate estimates when the user expands a profession. [Step 5 shared conventions](STEP5.md#shared-conventions)

## Deliverables

### Crafting Explorer

- Add **Crafting** to the main navigation and build the protected `/crafting` route. Use an Interactive Server component for the market selector and expandable branches. Reuse the item screener's `(Region, HouseId)` selection, house ordering, and `region` and `houseId` query parameters.
- Show initially collapsed profession sections with full-width headers styled like the other market controls. Merge recipes from all imported skill tiers directly under their profession and show each recipe ID once per profession. Order professions by name, then ID. Provide a **Sort by** control for the recipe lists, with **Name, A–Z** as the default and **ROI, highest first** as the alternative. Use the highest unrounded estimate ROI for recipes with faction alternatives. Break ROI ties by name and recipe ID, and name ties by recipe ID. Changing the sort reorders loaded recipes using their current estimates.
- Read the crafting catalog from the selected region's `static-forever-{region}` namespace and `en_GB` locale. Show complete imported definitions only when every ingredient and output has matching item metadata and eligible observations in the selected house. Render a recipe after its profession load confirms that every item has a representative price. Show an empty state when the selected market or expanded profession has no matching recipes. [Recipe import rules](STEP5-1.md#profession-and-recipe-discovery)
- Expanding a recipe shows a table of ingredients and outputs in catalog order, with the original fixed quantities or ranges. For each item, show the low, median, and high hourly P5 unit prices and the average listed units per scan in its seven-day window under **Avg volume**. Use the item screener's quantity-weighted P5 calculation and count scans with no eligible listings for the item as zero units in the average.
- Reuse `WowItemBadge` for ingredient and output names and available icons. Link the items using the current region and house ID. [Step 4 item visibility](STEP4.md#item-visibility-and-reference-data)

### On-Demand Pricing

- Initial rendering may read catalog and observation availability data. Start item analytics when a profession is expanded. Batch the distinct ingredient and output item IDs across that profession's recipes and reuse the returned statistics for every occurrence of an item. Opening a recipe uses the loaded statistics.
- Use each item's existing screener lookback for the selected house. Anchor its seven-day UTC window to its latest eligible snapshot, align the end to the next UTC midnight, and include both endpoints. Use the same eligible observations and hourly P5 series as the item screener. [Item analytics](STEP3-4.md#item-analytics) · [Lookback windows](STEP3-3.md#lookback-windows)
- Sort the available hourly P5 values by price and take the median. Each hour with data contributes one value. For an even count, use the arithmetic mean of the two middle hours. An item without eligible observations has no price. The item screener's low, high, and spread continue to use their existing calculations.
- Store the representative unit price in whole copper alongside the existing screener statistics under the same cache key. Add the field through an in-place migration. Populate it on cache misses and fill missing medians in existing rows when requested by an expanded profession. Reuse the existing import and expiry invalidation rules, and coordinate updates through the existing cache transaction path. Recipe totals are calculated from the returned item prices.
- Show a loading state inside the expanded profession and allow a failed load to be retried there. Discard results from superseded requests. Reset the tree on market change and request prices for the new market only as its professions are opened. Reopening a profession resolves the current item windows through the analytics service so imports and expiry can affect the result.

### Per-Craft Estimate

- **Cost** is the sum of ingredient quantities multiplied by their unit prices. **Revenue** is the sum of output quantities multiplied by their unit prices, after the 5% auction house cut used in [Step 5.3](STEP5-3.md). **Profit** is revenue minus cost. **ROI** is `Profit / Cost × 100`. The required ingredients and their positive quantities and prices make cost positive for a fully priced recipe. Show a signed percentage to one decimal place for an increase or decrease, and show `0.0%` at break-even. Show **Avg volume** as the sum of average listed units per scan across the estimate's distinct output items.
- Round **Avg volume** to the nearest whole unit for display in both the estimate and the item table. Round exact midpoints to the even integer. Use unrounded item averages when summing output volume.
- Use the imported fixed quantity or the midpoint of the imported range. Identify midpoint-based estimates in the UI and show the original ranges in the recipe details. When faction-specific outputs are present, they replace the generic output in the estimates. Show each faction-specific alternative as a separately labeled estimate using the same inputs and that alternative's outputs. Each estimate requires prices for every ingredient and the applicable outputs.
- Include break-even and loss estimates when prices are available. Estimates use auction observation prices and the stated cut. Vendor prices and auction deposits are outside this calculation.
- Use `decimal` for the recipe arithmetic and round the final money amounts for `WowMoney` per the shared copper convention. Calculate profit and percentage change before display rounding. Identify the pricing basis as **7-day median of hourly P5**. [Copper amounts](CONTEXT.md#copper-amounts)

## Acceptance Checks

- With the authenticated integration test host and migrated SQLite, verify the navigation link, regional catalog and house isolation, recipe membership, quantity display, and market-preserving links. Verify that recipes with missing metadata, partial price coverage, or observations only in another house are omitted.
- Verify that visiting `/crafting` leaves the item analytics caches untouched. Open a profession and verify that it requests statistics for its distinct recipe item IDs and shows recipes shared by multiple tiers once. Verify that switching houses discards an outstanding result for the former house.
- Verify the representative price with odd and even numbers of observed hours, including gaps and fractional hourly P5 values. Cover item-specific UTC bounds, first calculation and cache hits, an existing cache row without a median, and recalculation after an import or expiry invalidates the row. Verify that the screener still returns the same low, high, and spread.
- With two units of an ingredient priced at 100 copper per unit and one output unit priced at 300 copper, verify cost 200, revenue 285, profit 85, and a displayed ROI of `+42.5%`. With the same cost and an output unit priced at 180 copper, verify revenue 171, profit −29, and an ROI of `−14.5%`. Cover break-even, multiple ingredient rows, ranged quantities, faction alternatives replacing a generic output, and missing input or output prices.
- In a browser test, verify that opening a profession triggers its estimates, sorting by name or ROI reorders its recipes, opening a recipe reveals linked items and their seven-day statistics, and opening a profession after switching auction houses uses the newly selected market. Verify the **Avg volume** labels and midpoint rounding, including `0.5` displaying as `0` and `3.5` displaying as `4`. [Integration test conventions](CONTEXT.md#integration-tests)

## Implementation Handoff

- Add recipe detail links when [Step 5.3](STEP5-3.md) introduces the detail route. That milestone also introduces the recipe profit cache and hourly analysis.
- Update [STATE.md](STATE.md) after implementing and verifying Step 5.2. Complete Step 5.1 before implementing this milestone.
