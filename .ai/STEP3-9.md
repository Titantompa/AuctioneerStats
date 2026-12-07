# Step 3.9 — Request Statistics for Browser-Local Intervals

## Goal

Prepare the item chart's local hourly series by requesting statistics for intervals with UTC start and end times. Use the UTC cache from [Step 3.3](STEP3-3.md) and the detail page from [Step 3.7](STEP3-7.md). [Step 3](STEP3.md)

## Deliverables

### Browser Timezone and Interval Boundaries

- In `ItemAnalytics.razor`, resolve the browser's IANA timezone via `Intl.DateTimeFormat().resolvedOptions().timeZone` on the first interactive render. Reuse the existing browser timezone interop where applicable and resolve the ID with `TimeZoneInfo.FindSystemTimeZoneById`.
- Display the active timezone in the header. Use a labeled UTC fallback before detection and when the browser ID is unavailable or cannot be resolved.
- Construct slots from dated local start and end times in the presentation layer. Classify each slot by its local date, then convert its start and end separately to UTC using the offset applicable at each boundary. A slot that spans a daylight saving transition can be an hour shorter or longer in UTC. Pass the UTC bounds to the analytics service and use the corresponding local day and hour for chart labels and grouping.

### Controls

- Add the `7d`, `30d`, and `All` lookback selector. Changing it requests statistics for the applicable intervals for the current faction and item.
- Add `Compare Weekday vs. Weekend`, `All Days`, `Weekdays Only`, and `Weekends Only`. Apply these modes using the slots' local dates.

## Acceptance Checks

- Verify that the Saturday interval beginning January 11, 2025 at 00:00 in `Europe/Stockholm` starts Friday at 23:00 UTC and is classified as weekend. Also verify a local day shift with a timezone west of UTC.
- In `Europe/Stockholm`, verify that the local midnight-to-midnight interval covering March 30, 2025 is 23 hours in UTC and the one covering October 26, 2025 is 25 hours. Verify that local hour boundaries in a timezone with a fractional-hour offset retain the corresponding UTC minutes.
- Test all four day modes with known weekday and weekend observations, including a local hour observed on multiple days. Verify the price metrics and sample counts against the agreed aggregation rules.
- In a browser with a fixed timezone, verify the active badge, UTC fallback, and control changes. Verify that different UTC intervals requested from two timezones can coexist and that identical intervals can reuse the same cached statistics.

## Review Decisions

- Define how to handle a local boundary during a skipped or repeated hour, including how those hours appear in the chart.
- Define how to combine multiple dates for the same local hour and day group, including how sample counts affect the price aggregation.
