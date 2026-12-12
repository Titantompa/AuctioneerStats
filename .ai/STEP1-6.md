# Step 1.6 — Clean Up Downloaded Data

## Goal

Delete downloaded data, import history, and audit events by their 30-day expiry, including during Battle.net outages and when there are no active import targets.

## Requirements

- Every persisted record obtained from a download must have a UTC download timestamp, either on the record itself or on the import or snapshot it belongs to. Expiry is that timestamp plus 30 days. Reading saved data, retrying a request, or receiving an unchanged response leaves its timestamp intact.
- Run a hosted cleanup job after database initialization on startup and every hour thereafter. For each run, calculate the next scheduled cleanup time in UTC. Delete records whose expiry is at or before that time. For example, a run at 14:00 UTC with the next run scheduled for 15:00 UTC deletes records expiring by 15:00 UTC.
- During application downtime, records may pass their expiry. Purge them when WoWAHStats next starts.
- Include auction-house index data and commodity snapshots from [Step 1.4](STEP1-4.md), item metadata from [Step 1.5](STEP1-5.md), and associated downloaded rows or cached responses. Remove snapshot observations with their snapshot and invalidate stored HTTP validators when their cached data is removed. Preserve commodity observations by item ID when item metadata expires.
- Apply the same cleanup cutoff to import history and audit events. Import cycles and their per-house attempts expire 30 days after the cycle's `StartedUtc`. Audit events expire 30 days after their `TimestampUtc`.
- Base cleanup on persisted timestamps and run it independently of requests to Battle.net. Keep repeated runs safe and coordinate deletions with imports so an older version can expire without removing a newly downloaded replacement. [Blizzard Developer API Terms of Use](https://www.blizzard.com/en-gb/legal/a2989b50-5f16-43b1-abec-2ae17cc09dd6/blizzard-developer-api-terms-of-use)

## Acceptance

- With a controlled clock and migrated SQLite, verify that cleanup deletes already expired data and data expiring before or exactly at the next scheduled run. Verify that data expiring after that time remains.
- Verify startup cleanup after downtime, hourly cleanup without upstream access or import targets, and safe repeated runs. Cover index records, commodity snapshots and their observations, and item metadata.
- Verify that the cutoff removes import cycles with their per-house attempts and removes audit events, while preserving records that expire after the next scheduled run.
- Verify that an index removed by cleanup is unavailable as a refresh fallback, that the next successful import can rebuild data after its validator is removed, and that deleting expired metadata preserves unexpired commodity observations.
