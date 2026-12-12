# Step 3.9 — Compare Intraday Prices and Listed Supply

## Goal

Show how listed unit prices typically change over the day and how many units are usually listed at each price. Display the hourly price trends and the distribution of listed units together for the selected item, region, house, lookback, and local day group. [Step 3.8](STEP3-8.md) · [Step 3](STEP3.md)

## Deliverables

### Hourly Prices and Supply by Price

- Each saved `CommoditySnapshot` is a complete scan of one region and house, identified by `(Region, HouseId)`. Apply the listing eligibility rules from [Step 3.1](STEP3-1.md). A saved snapshot with no eligible listings for the selected item contributes zero units and counts toward the supply average. Failed and unchanged imports contribute neither units nor a snapshot to the average.
- Read snapshots and item observations in batches for the selected region and house. Group snapshots across dates by local clock hour and day group using the UTC intervals from Step 3.8. Use `UpstreamSnapshotUtc` when available and `DownloadedUtc` otherwise.
- Use the house choices, `7d` and `30d` windows, and fallback anchor defined in [Step 3.8](STEP3-8.md#controls). Use every saved snapshot in the selected window and day group. Calculate an hourly result even when only one snapshot is available.
- Build one listed-unit distribution per local hour and day group by summing eligible quantities at each exact, unrounded decimal unit price across the successful snapshots in the group. Use this distribution for both the price curves and the heatmap.
- Calculate hourly P5, P50, and P95 by accumulating units in ascending price order. For each percentile, take the first unit price where cumulative quantity reaches at least 5%, 50%, or 95%, respectively, of the hour's total listed quantity. Calculate all three percentiles before grouping prices into display bands. Dividing every quantity by the same snapshot count leaves these percentile prices unchanged. An hour with zero total listed units has no percentile prices.
- For each hour and price band, sum the quantities from the hourly distribution within that band and divide by the number of successful snapshots for the selected region and house in that hour and day group, including those with no eligible listings for the item. The result is average listed units per snapshot in that price band.

### Shared Price Bands

- Use the lowest hourly P5 and highest hourly P95 as the inclusive band bounds across every displayed hour with listings. In comparison mode, select those extrema across both day groups to give the two plots one shared range. Use the full observed range if the selected bounds coincide.
- Reuse the percentile and assignment calculations from [Step 3.7](STEP3-7.md#getliquiditydepthasync), which selects its bounds from the latest eligible scan. Configure the maximum band count in `appsettings.json` as `IntradayChart:MaxPriceBands`, a positive integer with a default of 25. Changing the maximum changes the band count while preserving the bounds and price axis.
- Divide the bracket range into equal-width bands. Use the configured maximum, reduced as needed so each band is at least one copper wide. Fold units below the bracket range into the bottom band and units above it into the top band. Assign an internal boundary price to the higher band and include the upper endpoint in the final band. Use unrounded decimal copper for band assignment. Calculate hourly percentiles from the original prices. [Copper amounts](CONTEXT.md#copper-amounts)
- For a single observed price, draw one supply band in the middle third of the price axis.

### Shared Price Axis

- In `ItemAnalytics.razor` or a component it renders, show a responsive chart spanning one local day from midnight to midnight, with unit buyout price on the y-axis. Render the supply distribution as a heatmap with one cell per hour and price band. Cell intensity represents average listed units per snapshot. Overlay the smoothed P5 and median price curves on the same price axis, with each hourly price point positioned at the center of its heatmap column. Show all hours at once without requiring hour selection.
- Match the y-axis limits to the lower and upper bracket bounds when they differ, so the bands fill the plot height. For a single observed price, use one copper below and above that price as the axis limits, with a lower limit of zero. Clip the curves to the plot area while keeping their full values in the tooltip.
- In comparison mode, render separate weekday and weekend plots with the same hour axis, price axis, bands, and color scale. Keep both plots visible when either group has no listings and show a centered message in the empty plot. Apply the selected lookback and day mode to the curves and heatmap together.
- Set each plot's height to 60% of the viewport height. Offer side-by-side and stacked layouts in comparison mode, with side by side as the default. Store the preference in the signed-in user's server session. Stack the plots in portrait viewports and restore the chosen layout when the viewport returns to landscape.
- Use a dark blue through blue to bright cyan heatmap. Normalize each positive cell using `log(1 + cell average) / log(1 + maximum cell average)`, where the maximum is taken across all displayed cells in the view. Label the legend in average listed units per snapshot.
- Draw `Smoothed P5` as a solid amber line and `Smoothed P50 (median)` as a dashed white line over it. Keep the curves and heatmap visible together. Use muted slate grid lines and format price-axis labels and price details with `WowMoney`.
- Use the chart background and leave a gap in both curves for an hour with zero eligible units or zero saved snapshots. Show the same no-listings message on inspection in either case. Show a no-listings message for an entire view with no eligible listings.
- Render the chart with Blazor and inline SVG. Keep the latest-scan depth table from [Step 3.7](STEP3-7.md) available on the item page.

### Tooltip and Touch Inspection

- Show a floating tooltip on hover and position it to keep the inspected cell visible. Keep it open while the pointer is over it so users can expand or collapse the explanation. In comparison mode, highlight the same hour and price band in both plots and show both groups in a shared tooltip. On touch screens, let users tap or drag to inspect cells and show the details below the plots.
- Show the local hour, selected price band, calculated and smoothed P5 and median, average units in the band, and average units across all prices. Show the average units folded into each end band when present and label them as included in the total. Keep scan counts and individual scan times out of the tooltip.
- Include a collapsible **Reading the chart** section, expanded by default. Remember its expanded or collapsed state in the signed-in user's server session. Use plain-language explanations along these lines.
  - **P5** is the price at the end of the cheapest 5% of listed units.
  - **Median (P50)** is the price at the end of the cheapest half of listed units.
  - **Smoothed prices** use neighboring hours to make daily price trends easier to see.
  - **Listed supply** is the average number of units sellers offered for sale in each scan. Brighter colors mean more units were listed.
  - **End bands** include listings priced below or above the regular band range.

### Price Curve Smoothing and Midnight Wrap

- Smooth P5 and median separately for each displayed day group. For every uninterrupted run of at least three hourly prices, apply a three-hour weighted moving average using weights `1/4`, `1/2`, and `1/4` for the previous, current, and next hours. At the ends of a run, divide by the sum of the available weights. Keep runs of one or two points at their calculated values.
- Draw the smoothed points using shape-preserving cubic Hermite interpolation (PCHIP). Use a straight segment for a two-point run and a dot for a single point.
- Treat the `23:00` and `00:00` hours as neighbors for smoothing and interpolation when both have prices. A run can continue across midnight, and when all 24 hours have prices, use neighbors modulo 24 when calculating the interpolation slopes. Build one segment from the `23:30` point to the following `00:30` point and split it at midnight so the left and right chart edges meet at the same price and slope. If either bordering hour has no price, leave the gap at midnight.

## Acceptance Checks

- Use two eligible weekday snapshots during the local 08:00 hour on different dates. Give the first 10 units at 100 copper and 30 units at 200 copper, and give the second 40 units at 200 copper. The combined distribution has 10 units at 100 copper and 70 units at 200 copper. Verify an hourly P5 of 100 copper, a P50 of 200 copper, and averages of 5 and 35 listed units in the corresponding bands.
- Set the maximum to two bands and use 4 units at 100 copper, 1 unit at 101 copper, and 95 units at 200 copper. Verify that P5 is exactly 101 copper even when 100 and 101 copper share a display band, and that P50 is 200 copper.
- Add a third successful 08:00 snapshot for the selected region and house with no eligible listings for the item. Verify that the band averages become 10 ÷ 3 and 70 ÷ 3 units and both price metrics stay the same. Verify that adding failed and unchanged attempts and snapshots from other houses or regions leaves those results unchanged. Verify that an hour with one snapshot can show prices and supply.
- Check the configured band maximum, the one-copper minimum width, an exact internal boundary, and the final band's upper endpoint. Verify that the bands fill the plot height when the bounds differ. For a single observed price, verify the centered band and one copper of axis range on either side.
- Verify that the lowest hourly P5 and highest hourly P95 define the band endpoints with different configured band counts. Put each extremum in a separate day group with few listed units and verify that both comparison plots include them. Verify that supply outside the bounds folds into the end bands, and that the sum of all band averages equals the average total listed units.
- Verify that the heatmap and curves share the same price coordinates. Check that equal average quantities have equal intensity across hours and day groups, with the highest cell average at full intensity. Verify that hours with zero eligible units and hours with zero saved snapshots have the same appearance and no-listings message.
- Verify that consecutive hourly prices of 100, 120, and 100 copper smooth to 110 copper at the middle hour while the tooltip shows both 120 and 110 copper. Check that smoothing and interpolation stop at gaps and that a two-point run and an isolated point render as specified.
- Use prices of 100, 120, 100, and 100 copper for `22:00`, `23:00`, `00:00`, and `01:00` respectively. Verify that the smoothed values for `23:00` and `00:00` are 110 and 105 copper. Verify the matching price and slope at the chart edges for a full day and for a shorter run across midnight. Remove a price bordering midnight and verify that the curve no longer wraps.
- In a browser, switch between `7d` and `30d` and through each day mode. Verify that the price curves and heatmap update together and all hours are visible. Check shared axes, synchronized inspection, the shared tooltip, and the empty-group message in comparison mode.
- Verify that comparison defaults to side by side in landscape and stacks in portrait. Check that the selected layout and tooltip explanation state persist across navigation and reload in the same session. Verify inspection by tap and drag in a touch viewport.
