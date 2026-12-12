# Step 3.1 — Calculate Snapshot and UTC Slot Statistics

## Goal

Compute price and supply statistics for one auction house and item as a pure calculation on Battle.net commodity snapshots and observations supplied by the caller. [Step 3](STEP3.md)

## Review Decisions

- Identify the selected auction house by `(Region, HouseId)`. The ruleset is encoded in `HouseId`.
- Use `CommoditySnapshot.UpstreamSnapshotUtc` as the snapshot time when present and `DownloadedUtc` otherwise. Both timestamps are UTC. [Auction snapshot history](CONTEXT.md#auction-snapshot-history)
- The dashboard's **Last Import** displays the latest retained `CommoditySnapshot.DownloadedUtc` in UTC with the `UTC` suffix. [Shared header](STEP2.md#shared-header)
- Use the importer’s aggregated observations directly. `UnitPriceCopper` is the price per unit and `Quantity` is the total listed units at that price for the item in the snapshot.

## Deliverables

### Snapshot Statistics

- Use observations for the selected auction house and item. Group eligible observations by `CommodityObservation.SnapshotId`. An observation is eligible when `UnitPriceCopper > 0` and `Quantity > 0`. Distinct snapshot IDs count separately, even at the same UTC snapshot time.
- Sort the eligible observations by unit price and sum their quantities for the snapshot's total listed units.
- For each percentile, select the first unit price whose cumulative quantity reaches `Ceiling(totalUnits × percentile)`. Calculate P5, P25, and the median this way. For fewer than 10 total units, set P5 to the minimum unit price.
- Return the snapshot ID, resolved UTC snapshot time, minimum unit price, P5, P25, median, and total listed units per snapshot. Keep price metrics as `decimal` copper amounts. Omit snapshots with zero eligible observations. [Copper amounts](CONTEXT.md#copper-amounts)

### UTC Slot Statistics

- Calculate statistics for each requested slot using the supplied UTC bounds and the resolved snapshot times. Include the start and exclude the end. Local calendar conversion belongs in [Step 3.8](STEP3-8.md).
- Calculate the median separately for each price metric. Order by that metric's value, then by UTC snapshot time and snapshot ID, all ascending. For an odd number of snapshots, take the middle value.
- For an even number of snapshots, weight the two middle values by their snapshots' total listed units. Both quantities are positive because snapshots contain eligible observations. If the middle values are `a` and `b` and their quantities are `qa` and `qb`, the result is `(a × qa + b × qb) / (qa + qb)`. [Median Across Observations](CONTEXT.md#median-across-observations)
- Return the price metrics as `decimal` copper amounts, the number of snapshots, and the arithmetic mean of total listed units per snapshot. Omit slots with zero snapshots.

## xUnit Test Cases

- Use two aggregated observations for one item in one snapshot, with 1 unit at 10 copper and 99 units at 20 copper. Verify a minimum of 10, P5 of 20, and a total supply of 100.
- With exactly 100 units priced across several levels, verify that P5, P25, and the median select ranks 5, 25, and 50, including a rank exactly on a price level's cumulative quantity boundary.
- Use two equal-supply snapshots priced at 10 and 11 copper in one slot. Verify that the calculator returns a slot median of `10.5m` copper.
- Verify the low-stock rule with nine units and check that zero unit prices and nonpositive quantities contribute neither prices nor supply.
- Use one snapshot downloaded at 09:05 UTC with an upstream timestamp of 08:55 UTC and one snapshot downloaded at 09:10 UTC without an upstream timestamp. Verify that the first goes in the 08:00–09:00 slot and the second goes in the 09:00–10:00 slot.
- Include identical observations in distinct snapshots and verify that each snapshot contributes independently. Cover snapshots with different resolved UTC times and snapshots that share a resolved UTC time.
- Include observations for another house in the same region, for the same house ID in another region, and for another item in the selected house. Verify that statistics use only the selected house and item.
- Use snapshots on one Monday at 08:05, 08:25, 08:45, and 09:15 UTC. Request slots from 08:00 to 09:00 and from 09:00 to 10:00 UTC. Verify separate slots, their counts and average supply, and that the odd-count median is the middle price.
- Verify that a snapshot at 09:00 UTC belongs to the 09:00–10:00 UTC slot and that slots with no snapshots are omitted.
- Use four snapshots in one slot with prices of 10, 20, 30, and 40 copper. Give the two middle snapshots supplies of one and three units, respectively. Verify that the calculation returns 27.5 copper.
