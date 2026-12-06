# Step 3.1 — Calculate Snapshot and UTC Slot Statistics

## Goal

Compute the price and supply statistics for one faction and item as a pure calculation, using the listings and UTC scan timestamps supplied by the caller. [Step 3](STEP3.md)

## Deliverables

### Snapshot Statistics

- Use the dataset's UTC `LastScannedTimestamp` as the snapshot timestamp. Group all eligible listings with the same `LastScannedTimestamp` into one snapshot. A listing is eligible when `BuyoutPrice > 0` and `Quantity > 0`.
- Normalize each listing to a unit price by dividing `BuyoutPrice` by `Quantity` before converting to whole copper. Round the quotient away from zero, then sort by the normalized price and sum the quantities for the snapshot's total listed units. [Copper amounts](CONTEXT.md#copper-amounts)
- For each percentile, select the first unit price whose cumulative quantity reaches `Ceiling(totalUnits × percentile)`. Calculate P5, P25, and the median this way. For fewer than 10 total units, set P5 to the minimum unit price.
- Return `LastScannedTimestamp`, minimum unit price, P5, P25, median, and total listed units per snapshot. An input with zero eligible listings yields an empty result.

### UTC Slot Statistics

- Derive `(DayOfWeekUtc, HourUtc)` from each snapshot's `LastScannedTimestamp`, with Sunday as `0`. Group snapshots by that pair and return up to 168 observed slots.
- Calculate the median separately for each price metric. Order the snapshots by that metric's value, using `LastScannedTimestamp` in ascending order to break ties. For an odd number of snapshots, take the middle value.
- For an even number of snapshots, interpolate between the two middle values when both have a positive underlying quantity. Use each snapshot's total listed units as the weight for its price statistic. If the middle values are `a` and `b` and their quantities are `qa` and `qb`, the result is `(a × qa + b × qb) / (qa + qb)`. When quantities are unavailable, use the arithmetic mean `(a + b) / 2`.
- Round any fractional median away from zero when converting it to whole copper. Record the number of distinct snapshots and the arithmetic mean of total listed units per snapshot.

## xUnit Test Cases

- One unit at 10 copper and a 99-unit stack with a buyout of 1,980 copper yield a minimum of 10, P5 of 20, and a total supply of 100.
- With exactly 100 units priced across several levels, verify that P5, P25, and the median select ranks 5, 25, and 50, including a rank exactly on a stack boundary.
- Verify that a 1-copper buyout for three units produces a unit price of 1 copper and that a 4-copper buyout for three units produces 2 copper.
- Verify the low-stock rule with nine units and check that zero buyouts and nonpositive quantities contribute neither prices nor supply.
- Use two listings with individual `ScannedTimestamp` values of Sunday 23:00 UTC and Monday 07:00 UTC and a shared `LastScannedTimestamp` of Monday 08:00 UTC. Verify that both contribute to one snapshot timestamped Monday 08:00 UTC and to a single Monday 08:00 slot with `SnapshotCount` equal to one.
- Use scans on three Mondays at 08:00 UTC and a scan at 09:00 UTC. Verify separate slots, their counts and average supply, and that the odd-count median is the middle price.
- Use four snapshots in one slot with prices of 10, 20, 30, and 40 copper. Give the two middle snapshots supplies of one and three units, respectively. Verify that the interpolated median is 27.5 copper before rounding and 28 copper as a whole amount.
- Verify that two middle values of 20 and 31 copper without quantities average to 25.5 copper before rounding and 26 copper as a whole amount.
