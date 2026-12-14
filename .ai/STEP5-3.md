# Step 5.3 — Recipe Statistics Page

Build a recipe detail page modeled on the item statistics page. Show the recipe's ingredients and outputs, and link ingredients to their item pages when those pages are available for the selected market.

Reuse the item page's market and local-time controls and calculate recipe estimates from cached item statistics for the inputs and outputs. Use quantity-weighted P5 prices to show hourly input costs, output revenue after the 5% auction house cut, and same-hour profit. Include the best local hours to buy inputs and sell outputs, estimated cross-hour profit, and the number of crafts supported by current ingredient supply when the data supports these figures.

## Recipe Profit Cache

- Cache recipe profit calculations and recompute them on demand after invalidation.
- Use the same market, time-window, and observation eligibility rules as the underlying item statistics. Invalidate affected recipe entries in the same transaction when a commodity import or snapshot expiry changes the observations used for any ingredient or output. [Item cache behavior](STEP3-3.md#cache-behavior)
- Invalidate all cached entries for a recipe when its definition changes or expires.
- Expire cached calculations after 30 days from their UTC calculation time under the existing cleanup policy. Invalidate earlier when a recipe or commodity dependency changes or expires. [Downloaded data cleanup](STEP1-6.md)

Review the exact calculations, hourly alignment, treatment of missing prices and vendor costs, cache design, and presentation in this milestone.
