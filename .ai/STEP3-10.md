# Step 3.10 — Chart Local Prices and Estimate Buy/Sell Profit

## Goal

Finish the item page with the local price series from [Step 3.9](STEP3-9.md) and per-unit buy and sell estimates. [Step 3](STEP3.md)

## Deliverables

### Intra-Day Price Chart

- In `ItemAnalytics.razor` or a component it renders, show a responsive inline SVG line/area chart over `00:00` through `23:00` local time. Plot `P5UnitPrice` and follow the selected lookback and day split. In comparison mode, use cyan or sky for weekdays and amber for weekends.
- Show local hour and sample count in the hover tooltip, with `P5UnitPrice`, `MinUnitPrice`, and `MedianUnitPrice` formatted by `WowMoney`. Treat missing hours as missing observations and show an empty state when the current view has no observations.
- Render the chart with Blazor and inline SVG.

### Buy and Sell Callouts

- Show the best local buy hour and sell hour based on the lowest and highest available hourly P5 in the applicable series. Display the price at each hour with `WowMoney`.
- Show estimated net profit per unit as `sell P5 × 0.95 − buy P5`, deducting the 5% auction-house cut from sale proceeds. Calculate the applicable local series from scan history so the callouts use unrounded decimal P5 values. Apply the whole-copper rule to the final result for display. [Copper amounts](CONTEXT.md#copper-amounts) · [UTC cache schema](STEP3-2.md)

## Acceptance Checks

- Use a known local series with its lowest P5 at 08:00 (100 copper) and highest at 19:00 (120 copper). Verify both callout hours and an estimated profit of 14 copper per unit.
- With a buy price of 100 copper, verify that selling at 106 rounds the 0.7-copper estimate to 1 copper and that selling at 105 rounds the −0.25-copper estimate to −1 copper.
- With an unrounded buy price of 100.9 copper and sell price of 106.1 copper, verify that the estimate before display rounding is −0.105 copper.
- Cover tied hours and a series with no observations. Verify that hours without observations cannot supply either callout.
- In a browser, switch the lookback and each day mode. Verify the displayed curves, tooltip values and sample counts, and that missing hours appear as gaps.

## Review Decisions

- Choose how callouts use the two series in comparison mode and how to break tied hours.
