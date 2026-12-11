# Step 3.9 — Request Statistics for Browser-Local Intervals

## Goal

Prepare the item chart's local hourly groups for prices and listed supply by constructing intervals with UTC start and end times. Use the detail page from [Step 3.7](STEP3-7.md) and reuse the UTC cache from [Step 3.3](STEP3-3.md) for whole-slot statistics. [Step 3](STEP3.md)

## Deliverables

### Browser Timezone and Interval Boundaries

- In `ItemAnalytics.razor`, resolve the browser's IANA timezone via `Intl.DateTimeFormat().resolvedOptions().timeZone` on the first interactive render. Reuse the existing browser timezone interop where applicable and resolve the ID with `TimeZoneInfo.FindSystemTimeZoneById`.
- Display the active timezone in the header. Use a labeled UTC fallback before detection and when the browser ID is unavailable or cannot be resolved.
- Construct slots from dated local start and end times in the presentation layer. Classify each slot by its local date, then convert its start and end separately to UTC using the offset applicable at each boundary. A slot that spans a daylight saving transition can be an hour shorter or longer in UTC. Pass the UTC bounds to the analytics service and use the corresponding local day and hour for chart labels and grouping.
- Skip nonexistent local times during spring-forward. During fall-back, keep both occurrences of a repeated local time as separate UTC intervals and pool their observations into the same local date and hour group. Split intervals at the transition when it falls within an hour. Use start-inclusive, end-exclusive UTC slots so each scan belongs to one interval. The chart retains 24 local-hour columns.

### Controls

- Add the `7d`, `30d`, and `All` lookback selector, defaulting to `30d`. Changing it requests statistics for the applicable intervals for the current faction and item. Anchor the dated windows to the latest eligible snapshot for that item and faction. For `7d` and `30d`, include the anchor's local date and the preceding 6 or 29 local calendar dates, ending at the start of the next local date. `All` includes every eligible snapshot for the item and faction.
- Add `Compare Weekday vs. Weekend`, `All Days`, `Weekdays Only`, and `Weekends Only`, defaulting to `All Days`. Apply these modes using the slots' local dates.
- Show a prominent warning on the item page when the selected item and faction have no eligible snapshot in the 72 hours ending at the current UTC time. If an older snapshot exists, say that the item has not been seen in a scan in the last three days. If there is no eligible snapshot at all, say that the item has never been seen in a scan for the selected faction. Keep this freshness check independent of the lookback and day mode.

### Handoff to Step 3.10

- Keep each dated slot's UTC bounds, local date, local clock hour, and day group available for [Step 3.10](STEP3-10.md). Keep slots with no whole-slot statistics in the grouping so Step 3.10 can determine whether a successful scan covered the faction during those intervals.
- Step 3.9 requests whole-slot summaries from the existing UTC cache. Step 3.10 uses the same UTC intervals to read quantities at exact, unrounded decimal unit prices and identify successful scans that covered the selected faction, including scans with no eligible listings for the item. These inputs let the chart distinguish zero listed supply in an observed hour from an hour with no observation.

## Acceptance Checks

- Verify that the Saturday interval beginning January 11, 2025 at 00:00 in `Europe/Stockholm` starts Friday at 23:00 UTC and is classified as weekend. Also verify a local day shift with a timezone west of UTC.
- In `Europe/Stockholm`, verify that the local midnight-to-midnight interval covering March 30, 2025 is 23 hours in UTC and the one covering October 26, 2025 is 25 hours. Verify that local hour boundaries in a timezone with a fractional-hour offset retain the corresponding UTC minutes.
- In `Europe/Stockholm`, verify that March 30 has no `02:00` interval and that both occurrences of `02:00` on October 26 contribute to the same local-hour group. Verify that a scan on a shared UTC boundary is counted once.
- Verify that the default `30d` view includes the latest item snapshot's local date and the preceding 29 local dates, even when a newer scan for the faction omits the item. With a fixed current UTC time, verify the freshness warning for a snapshot older than 72 hours and for an item with no eligible snapshots. Verify that a snapshot exactly 72 hours old qualifies as recent and that changing the lookback or day mode does not change the warning.
- Verify that `All Days` is selected by default. Test all four day modes with known weekday and weekend observations, including a local hour observed on multiple dates. Check the UTC intervals assigned to each local hour and day group, including an interval with no cached summary. [Step 3.10](STEP3-10.md) verifies the price and supply aggregation from the underlying observations.
- In a browser with a fixed timezone, verify the active badge, UTC fallback, and control changes. Verify that different UTC intervals requested from two timezones can coexist and that identical intervals can reuse the same cached statistics.

