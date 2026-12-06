# Step 3.8 — Project UTC Statistics into Browser Local Time

## Goal

Prepare the local hourly series that the item chart will render, using the UTC cache from [Step 3.3](STEP3-3.md) and the detail page from [Step 3.6](STEP3-6.md). [Step 3](STEP3.md)

## Deliverables

### Browser Timezone and Projection

- In `ItemAnalytics.razor`, resolve the browser's IANA timezone via `Intl.DateTimeFormat().resolvedOptions().timeZone` on the first interactive render. Reuse the existing browser timezone interop where applicable and resolve the ID with `TimeZoneInfo.FindSystemTimeZoneById`.
- Display the active timezone in the header. Use a labeled UTC fallback before detection and when the browser ID is unavailable or cannot be resolved.
- Implement `ProjectToLocalTimeZone` in the presentation layer. Convert the UTC weekday and hour to a local weekday and hour before classifying a slot as a weekday or weekend. Carry the price metrics and snapshot counts into the projected series. Keep the cache in UTC.

### Controls

- Add the `7d`, `30d`, and `All` lookback selector. Changing it requests the corresponding UTC grid for the current faction and item.
- Add `Compare Weekday vs. Weekend`, `All Days`, `Weekdays Only`, and `Weekends Only`. Apply these modes to the projected local observations.

## Acceptance Checks

- With a fixed winter reference date, verify that Friday, January 10, 2025 at 23:00 UTC projects to Saturday at 00:00 in `Europe/Stockholm` and is classified as weekend. Also verify the reverse local day shift with a timezone west of UTC.
- Test all four day modes with known weekday and weekend observations, including a local hour observed on multiple days. Verify the price metrics and sample counts against the agreed aggregation rules.
- In a browser with a fixed timezone, verify the active badge, UTC fallback, and control changes. Verify that looking at the same data from two timezones leaves the stored UTC slot keys and values intact.

## Review Decisions

- Choose the dated reference week to project date-free UTC slots, or decide whether to retain dates for historically accurate daylight saving offsets. Specify how fractional-hour offsets map to local buckets.
- Define how to combine multiple projected observations in the same local hour and day group, including how sample counts affect the price aggregation.
