# Step 3.1 — Calculate Snapshot and UTC Slot Statistics

## Goal

Compute the price and supply statistics for one faction and item as a pure calculation, using the listings and UTC file scan times supplied by the caller. [Step 3](STEP3.md)

## Deliverables

### Snapshot Statistics

- Group eligible listings for the selected faction and item by `ImportedFileId`. Each group is one snapshot at the file's UTC scan time (`ImportedFile.LatestScannedAt`, copied to `AuctionEntry.LastScannedTimestamp`). A listing is eligible when `BuyoutPrice > 0` and `Quantity > 0`. Each import contributes its own snapshot, including distinct imports at the same UTC scan time. [Auction scan history](CONTEXT.md#auction-scan-history)
- Divide `BuyoutPrice` by `Quantity` using `decimal` arithmetic. Sort by the unrounded unit price and sum the quantities for the snapshot's total listed units. [Copper amounts](CONTEXT.md#copper-amounts)
- For each percentile, select the first unit price whose cumulative quantity reaches `Ceiling(totalUnits × percentile)`. Calculate P5, P25, and the median this way. For fewer than 10 total units, set P5 to the minimum unit price.
- Return `ImportedFileId`, `LastScannedTimestamp`, minimum unit price, P5, P25, median, and total listed units per snapshot. Keep price metrics as `decimal` copper amounts. An input with zero eligible listings yields an empty result.

### UTC Slot Statistics

- Calculate statistics for each requested slot using the supplied UTC bounds and the snapshots' `LastScannedTimestamp` values. Include the start and exclude the end. Local calendar conversion belongs in [Step 3.9](STEP3-9.md).
- Calculate the median separately for each price metric. Order by that metric's value, then by file scan time and `ImportedFileId`, all ascending. For an odd number of snapshots, take the middle value.
- For an even number of snapshots, weight the two middle values by their snapshots' total listed units. Both quantities are positive because snapshots contain eligible listings. If the middle values are `a` and `b` and their quantities are `qa` and `qb`, the result is `(a × qa + b × qb) / (qa + qb)`. [Median Across Observations](CONTEXT.md#median-across-observations)
- Return the price metrics as `decimal` copper amounts, the number of snapshots, and the arithmetic mean of total listed units per snapshot. Omit slots with zero snapshots.

## xUnit Test Cases

- One unit at 10 copper and a 99-unit stack with a buyout of 1,980 copper yield a minimum of 10, P5 of 20, and a total supply of 100.
- With exactly 100 units priced across several levels, verify that P5, P25, and the median select ranks 5, 25, and 50, including a rank exactly on a stack boundary.
- Verify that buyouts of 1 and 4 copper for stacks of three units produce decimal unit prices of `1m / 3m` and `4m / 3m`. Place them in two equal-supply snapshots in one slot and verify that the interpolated median uses those fractional prices. Its whole-copper value at the storage or display boundary is 1 copper.
- Verify the low-stock rule with nine units and check that zero buyouts and nonpositive quantities contribute neither prices nor supply.
- Use three listings from one file with `ScannedTimestamp` values of Sunday 23:00 UTC, Monday 07:00 UTC, and Monday 07:00 UTC. Verify that all three contribute to one snapshot at the file-level `LastScannedTimestamp` of Monday 08:00 UTC.
- Include the same listing in distinct imported files and verify that each file contributes to its own snapshot. Cover files with different scan times and files that share a scan time.
- Use scans on one Monday at 08:05, 08:25, 08:45, and 09:15 UTC. Request slots from 08:00 to 09:00 and from 09:00 to 10:00 UTC. Verify separate slots, their counts and average supply, and that the odd-count median is the middle price.
- Verify that a snapshot at 09:00 UTC belongs to the 09:00–10:00 UTC slot and that slots with no snapshots are omitted.
- Use four snapshots in one slot with prices of 10, 20, 30, and 40 copper. Give the two middle snapshots supplies of one and three units, respectively. Verify that the calculation returns 27.5 copper.
