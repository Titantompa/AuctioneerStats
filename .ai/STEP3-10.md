# Step 3.10 — Compare Intraday Prices and Listed Supply

## Goal

Show how listed unit prices typically change over the day and how many units are usually listed at each price. Display the hourly price trends and the distribution of listed units together for the selected item, faction, lookback, and local day group. [Step 3.9](STEP3-9.md) · [Step 3](STEP3.md)

## Deliverables

### Hourly Prices and Supply by Price

- Treat every successful scan import as a complete snapshot for each faction it covers. Apply the listing eligibility rules from [Step 3.1](STEP3-1.md). A successful snapshot with no eligible listings for the selected item contributes zero units to every price band and has no price metrics. Failed imports contribute no observations.
- Group successful snapshots for the selected faction across dates by local clock hour and day group using the UTC intervals from Step 3.9. Determine faction coverage independently of the selected item's listings. Use the scan timestamp to place the snapshot in an hour. Snapshot data must carry faction coverage and scan time even when there are no eligible listings in that faction, where the source provides those details. Existing imports can use saved faction rows as evidence of coverage. Leave coverage or time unknown when it cannot be recovered.
- Offer only factions with a saved listing for the item. For `7d` and `30d`, use the latest eligible item snapshot as the anchor. If all saved listings for the selected faction and item are ineligible, use the latest dated snapshot covering that faction. For `All`, include every dated snapshot covering the selected faction.
- Add an in-place migration that retains existing data and backfills faction coverage from successful imports with saved faction entries. [Database migration policy](CONTEXT.md#database-migration-policy)
- Build one listed-unit distribution per local hour and day group by summing eligible quantities at each exact, unrounded decimal unit price across the successful snapshots in the group. Use this distribution for both the price curves and the heatmap.
- Calculate hourly P5 and P50 by accumulating units in ascending price order. For each percentile, take the first unit price where cumulative quantity reaches at least 5% or 50%, respectively, of the hour's total listed quantity. Calculate both percentiles before grouping prices into display bands. Dividing every quantity by the same snapshot count leaves these percentile prices unchanged. An hour with zero total listed units has no percentile prices.
- Use a common set of price bands across every hour and both day groups in comparison mode. Use up to 25 equal-width bands over the observed unit-price range within the plotted axis, or one band for a single observed price. Assign an internal boundary price to the higher band and include the upper endpoint in the final band. Use unrounded decimal unit prices for band assignment. [Copper amounts](CONTEXT.md#copper-amounts)
- For each hour and price band, sum the quantities from the hourly distribution within that band and divide by the number of successful snapshots for the selected faction in that hour and day group, including those with no eligible listings for the item. The result is average listed units per snapshot in that price band.

### Shared Price Axis

- In `ItemAnalytics.razor` or a component it renders, show a responsive chart spanning one local day from midnight to midnight, with unit buyout price on the y-axis. Render the supply distribution as a heatmap with one cell per hour and price band. Cell intensity represents average listed units per snapshot. Overlay the smoothed P5 and median price curves on the same price axis, with each hourly price point positioned at the center of its heatmap column. Show all hours at once without requiring hour selection.
- In comparison mode, render separate weekday and weekend plots with the same hour axis, price axis, price bands, and volume color scale. Apply the selected lookback and day mode to both prices and volume.
- Set the top of the price axis 5% of the plotted price span above the highest smoothed price in the view. For a flat curve at the lowest observed price, pad both ends by 5% of that price. Include units priced above the axis in hourly supply totals and report them separately in the tooltip.
- Label the curves `Smoothed P5` and `Smoothed P50 (median)`, label the volume scale, and show the calculated hourly percentile prices in the tooltip. Format price-axis labels and price details with `WowMoney`. Keep scan counts and individual scan times out of the chart. Show zero supply for observed hours with no eligible item listings and missing data for hours with no successful scan of the faction. Leave gaps in the price curves for both cases. If successful scans cover the faction but none contain eligible item listings in the current view, show a zero-supply state. Show a separate empty state when there are no observations.
- Render the chart with Blazor and inline SVG. Keep the latest-scan depth table from [Step 3.8](STEP3-8.md) available on the item page.

### Price Curve Smoothing and Midnight Wrap

- Smooth P5 and median separately for each displayed day group. For every uninterrupted run of at least three hourly prices, apply a three-hour weighted moving average using weights `1/4`, `1/2`, and `1/4` for the previous, current, and next hours. At the ends of a run, divide by the sum of the available weights. Keep runs of one or two points at their calculated values. Apply smoothing only to the plotted curves.
- Draw the smoothed points using shape-preserving cubic Hermite interpolation (PCHIP). Use a straight segment for a two-point run and a dot for a single point.
- Treat the `23:00` and `00:00` hours as neighbors for smoothing and interpolation when both have prices. A run can continue across midnight, and when all 24 hours have prices, use neighbors modulo 24 when calculating the interpolation slopes. Build one segment from the `23:30` point to the following `00:30` point and split it at midnight so the left and right chart edges meet at the same price and slope. If either bordering hour has no price, leave the gap at midnight.

## Acceptance Checks

- Use two eligible weekday snapshots during the local 08:00 hour on different dates. Give the first 10 units at 100 copper and 30 units at 200 copper, and give the second 40 units at 200 copper. The combined distribution has 10 units at 100 copper and 70 units at 200 copper. Verify an hourly P5 of 100 copper, a P50 of 200 copper, and averages of 5 and 35 listed units in the corresponding bands.
- Use 4 units at 100 copper, 1 unit at 101 copper, and 95 units at 200 copper. Verify that P5 is exactly 101 copper even when 100 and 101 copper share a display band, and that P50 is 200 copper.
- Add a third successful 08:00 snapshot that covers the faction and contains no eligible listings for the item. Verify that the band averages become 10 ÷ 3 and 70 ÷ 3 units and that both price metrics stay the same. Add a failed import and another faction's snapshot and verify that the results stay the same.
- Add an hour with a different number of successful snapshots and verify that equally stocked price bands have equal intensity. Test an exact band boundary and a single-price range. Verify that visible band values plus supply above the axis equal the average total listed units for the hour.
- Add a listing far above the percentile curves. Verify that the axis follows the curves, the listing contributes to the hourly total, and comparison mode uses the peak across both curves.
- Verify that the price curves and heatmap share the same price coordinates. Check that an observed hour with zero supply differs from a missing hour, and verify both the zero-supply and no-observations states for the whole view.
- Verify that consecutive hourly prices of 100, 120, and 100 copper smooth to 110 copper at the middle hour while the tooltip shows 120 copper. Check that smoothing and interpolation stop at missing hours and that a two-point run and an isolated point render as specified.
- Use prices of 100, 120, 100, and 100 copper for `22:00`, `23:00`, `00:00`, and `01:00` respectively. Verify that the smoothed values for `23:00` and `00:00` are 110 and 105 copper. Verify the matching price and slope at the chart edges for a full day and for a shorter run across midnight. Remove a price bordering midnight and verify that the curve no longer wraps.
- In a browser, switch the lookback and each day mode and verify that the price curves and heatmap update together. Verify the shared axes and color scale in comparison mode and that both charts remain readable without selecting an hour.
