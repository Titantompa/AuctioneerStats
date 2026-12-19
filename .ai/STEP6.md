# Step 6: Explorable Item Category Tree (`/browse`)

## Goal

Build a collapsible browser of historical auction statistics at `/browse`. Organize items by catalog class and subclass so users can discover arbitrage candidates and crafting materials by category.

## Requirements

### Category discovery

- Extend `IItemLookupService` and `ItemLookupService` with `GetCategoryTreeAsync(string region, int houseId, CancellationToken cancellationToken)`. Use the selected house's distinct items with retained observations and matching regional `en_GB` metadata. Include an item that meets those criteria even if it is absent from the latest scan. [Step 3.4 lookup](STEP3-4.md#item-lookup), [Step 4 eligibility](STEP4.md#item-visibility-and-reference-data)
- Group by class ID and by subclass ID within each class. Sort both levels alphabetically by their display labels and show each node's distinct item count. Use Step 4's numeric fallback labels. Require both the class ID and subclass ID when looking up items in a subclass. [Step 4 metadata](STEP4.md#item-metadata)
- Use one alphabetical group for subclasses with up to 30 items. For larger subclasses, group items by the first character of their names, ignoring case. Combine consecutive initials in order as long as their total stays at or below 30. Give an initial with more than 30 items its own range containing all its items. Label ranges by their initials, such as **A–C** or **S**. Sort names case-insensitively within each range and break ties by item ID.

### Browse page and lazy loading

- Add the protected Interactive Server page `WoWAHStats/Components/Pages/BrowseCategories.razor` at `/browse`. Use the Dashboard's auction house options and Alliance-first ordering. Use a responsive two-column layout with the tree on the left and results on the right.
- On entry or after a house change, load the tree and prompt the user to select a subclass. Expanding a class reveals its subclasses. Selecting a subclass with up to 30 items loads its results. Selecting a larger subclass reveals its alphabetical ranges and prompts the user to select a range, even if all its items share one initial.
- Prepare labels, counts, and ranges from item lookup data. Request statistics through `IArbitrageAnalyticsService` in one cancellable batch for the selected group. A single-initial range can contain more than 30 items. Cancel or discard pending results after a house or group change, and provide a loading state and retry for a failed request.
- Show the selected class, subclass, and range where applicable in the breadcrumb. The inline name filter matches a case-insensitive literal substring within the selected group. Show the number of matching rows and allow sorting within the selected group. Filtering and sorting use already loaded results.
- Display a linked `WowItemBadge` at size `sm`, item level, **7-day quantity-weighted P5** in `WowMoney`, and **7-day P5 spread** in the existing `SpreadBadge` with its green threshold of 15%. Use tabular numerals. Item links carry `region` and `houseId`. Keep items with unavailable statistics visible and mark those values as unavailable.
- Present historical statistics and category counts. Omit current minimum price, current stock, available quantity, and the **In Stock Only** toggle. [Product focus](../AGENTS.md#product-focus)

### Historical statistics

- For **7-day quantity-weighted P5**, use the current UTC time to set a window of 168 hours ending at the start of the next UTC hour. At 14:21 UTC the window ends at 15:00 UTC and starts at 15:00 UTC seven days earlier. Include the start and exclude the end. Use `UpstreamSnapshotUtc ?? DownloadedUtc` to place each saved snapshot in the window. [Auction snapshot history](CONTEXT.md#auction-snapshot-history)
- For each requested item, pool observations with positive unit price and quantity from all snapshots in that window for the selected house. Sum units by unit price and walk prices in ascending order. Return the first price where cumulative units reach 5% of the total. Return unavailable when the window contains no eligible observations. The calculation uses one distribution across the full window. [Percentile helper](../Core/Statistics/PriceBrackets.cs)
- Use the Dashboard's existing **7-day P5 spread**. Its window is anchored to each item's latest eligible snapshot and uses the existing UTC day alignment. It measures the range between the hourly P5 extrema as a percentage of the low using unrounded prices. [Step 3.3 lookback windows](STEP3-3.md#lookback-windows), [Step 3.4 item analytics](STEP3-4.md#item-analytics)

### Existing median usage

`GetCraftingItemStatsAsync` reads `MedianHourlyP5Copper`, the equal-weight median of populated hourly P5 values. The Crafting explorer uses it for the profession's ingredient costs and output proceeds and displays it in expanded recipe tables. Item pages use the same pricing path to qualify **Produced by** and **Used in** recipe links. [Analytics service](../WoWAHStats/Services/ArbitrageAnalyticsService.cs), [Crafting explorer](../WoWAHStats/Services/CraftingExplorer.cs)

### Top navigation

- Add **Browse** (`/browse`) to the current menu in `WoWAHStats/Components/Layout/MainLayout.razor`. Step 2 removed the Upload Scan link, and `/upload` returns 404. [Step 2](STEP2.md)

## Acceptance checks

- Verify region and house scoping, label fallbacks, distinct item counts, and that identical subclass IDs in different classes stay separate. Include an item observed only in an older retained scan.
- Verify that three consecutive initials with 10 items each form a 30-item range, that a single initial with 32 items has its own range, and that mixed capitalization keeps one initial together. Verify zero analytics requests on page entry, class expansion, and large subclass expansion, including a subclass with only one oversized initial. Selecting a range fetches only that range's item IDs. Switching the house or range during loading cannot show results from the previous selection.
- Verify the P5 window includes its start and an observation in the current hour, and excludes its end. With one unit each at 10 and 20 copper in two quiet hours and 100 units at 30 copper in a third hour, verify that the pooled P5 is 30 copper. Verify that an empty window yields unavailable.
- Compare the Browse spread to the Dashboard spread for the same item and house. Verify unavailable statistics, the 15% badge threshold, the protected route, and market-scoped item links. [Integration test conventions](CONTEXT.md#integration-tests)

## Scope and handoff

- Derive the tree and ranges from the existing catalog and observations. Custom tagging, drag-and-drop, and schema migrations are outside this step.
- Update [STATE.md](STATE.md) after implementing and verifying the step.

