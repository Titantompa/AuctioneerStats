# Step 3.8 — Request Statistics for Browser-Local Intervals

## Goal

Prepare the item chart's local hourly groups for prices and listed supply by constructing intervals with UTC start and end times. Use the detail page from [Step 3.6](STEP3-6.md) and reuse the UTC cache from [Step 3.3](STEP3-3.md) for whole-slot statistics. [Step 3](STEP3.md)

## Deliverables

### Browser Timezone and Interval Boundaries

- On the first interactive render of `ItemAnalytics.razor`, call the following JavaScript module helper and resolve the returned IANA ID with `TimeZoneInfo.FindSystemTimeZoneById`.

```js
export function getBrowserTimeZone() {
    try {
        return globalThis.Intl?.DateTimeFormat().resolvedOptions().timeZone ?? null;
    } catch {
        return null;
    }
}
```

- Display the active timezone in the header. Use a labeled UTC fallback before detection and when the browser ID is unavailable or cannot be resolved.
- Construct slots from dated local start and end times in the presentation layer. Classify each slot by its local date, then convert its start and end separately to UTC using the offset applicable at each boundary. A slot that spans a daylight saving transition can be an hour shorter or longer in UTC. Pass the UTC bounds to the analytics service and use the corresponding local day and hour for chart labels and grouping.
- Skip nonexistent local times during spring-forward. During fall-back, keep both occurrences of a repeated local time as separate UTC intervals and pool their observations into the same local date and hour group. Split intervals at the transition when it falls within an hour. Use start-inclusive, end-exclusive UTC slots so each scan belongs to one interval. The chart retains 24 local-hour columns.

### Controls

- Place the controls and a short summary of the selected local date range above liquidity depth. Update the summary and request the applicable intervals when the selection changes. The chart follows in Step 3.9.
- Identify the selected region and house by `(Region, HouseId)`. Offer only pairs with a saved observation for the item. Keep the existing 404 response for a requested pair with no such observation.
- Offer `7d`, `30d` (default), and `All`. For `7d` and `30d`, anchor the window to the latest eligible item snapshot for the selected region and house. If all saved observations for the item are ineligible, use the latest snapshot for that region and house. Include the anchor's local date and the preceding 6 or 29 local calendar dates, ending at the start of the next local date.
- For `All`, span the local dates of the earliest through latest retained snapshots for the selected region and house, inclusive. Include scans that omit the item, even before its first or after its last listing.
- Add `Compare Weekday vs. Weekend`, `All Days`, `Weekdays Only`, and `Weekends Only`, defaulting to `All Days`. Apply these modes using the slots' local dates.
- Store both selections in the signed-in user's server session. Restore them across reloads and navigation between items, regions and houses. Start each new session with the defaults.

### Freshness warning

- Check the selected item, region and house independently of both controls. Show no warning if an eligible item snapshot falls within the 72 hours ending at the current UTC time, including both endpoints. Otherwise, show a prominent warning on the item page.
- If an older eligible snapshot exists, display “This item has not been seen in a scan in the last three days.”
- If saved observations exist but none qualify, display “We couldn't find a valid listing for this item in the saved scans for this auction house.”

### Batch statistics

- Request whole-slot summaries in batches through the analytics service. Batch cache reads, observation queries for missing intervals, calculations and writes wherever possible. Avoid a separate database query or transaction for each hour. Preserve the existing exact UTC cache keys, calculations and transactional protection against concurrent imports and expiry.

### Handoff to Step 3.9

- Keep each dated slot's UTC bounds, local date, local clock hour, and day group available for [Step 3.9](STEP3-9.md). Retain slots without a summary so the chart can distinguish zero listed supply from a missing scan.
- Step 3.9 uses the same UTC intervals to read quantities at exact, unrounded decimal unit prices and identify successful snapshots for the selected region and house, including those with no eligible listings for the item.

## Acceptance Checks

- Verify that the Saturday interval beginning January 11, 2025 at 00:00 in `Europe/Stockholm` starts Friday at 23:00 UTC and is classified as weekend. Also verify a local day shift with a timezone west of UTC.
- In `Europe/Stockholm`, verify that the local midnight-to-midnight interval covering March 30, 2025 is 23 hours in UTC and the one covering October 26, 2025 is 25 hours. Verify that local hour boundaries in a timezone with a fractional-hour offset retain the corresponding UTC minutes.
- In `Europe/Stockholm`, verify that March 30 has no `02:00` interval and that both occurrences of `02:00` on October 26 contribute to the same local-hour group. Verify that a scan on a shared UTC boundary is counted once.
- Verify that the default `30d` view includes the latest eligible item snapshot's local date and the preceding 29 local dates, even when a newer scan for the selected region and house omits the item. With a fixed current UTC time, verify the freshness warning for a snapshot older than 72 hours and for an item with no eligible snapshots. Verify that a snapshot exactly 72 hours old qualifies as recent and that changing the lookback or day mode does not change the warning.
- Verify that `All` includes scans before the first and after the last item listing, excluding other regions and houses. For an item with only ineligible observations, verify the fallback anchor for both dated windows and the missing-listing warning. Verify 404 for a requested region and house with no saved observation for the item.
- Verify that a batch containing cached, uncached and empty intervals matches single-slot results and retains empty intervals. Check that the default window does not issue one query or transaction per hour.
- Verify that `All Days` is selected by default. Test all four day modes with known weekday and weekend observations, including a local hour observed on multiple dates. Check the UTC intervals assigned to each local hour and day group, including an interval with no cached summary. [Step 3.9](STEP3-9.md) verifies the price and supply aggregation from the underlying observations.
- In a browser with a fixed timezone, verify the active badge, UTC fallback, and control changes. Verify that different UTC intervals requested from two timezones can coexist and that identical intervals can reuse the same cached statistics.
- Verify that the date summary reflects the selected local window above liquidity depth. Change both controls, reload and switch houses within the same session. Verify that the choices persist and a separate session starts with the defaults.
