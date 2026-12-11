# Step 1.3 — Importer Connectivity and Audit Events

## Goal

Add a `BackgroundService` in `Importer` that checks connectivity to Battle.net every five minutes.

## Requirements

- Register the `Importer` worker as a hosted service in the `WoWAHStats` web app process. Use the same Battle.net OAuth client registration and credential configuration as [user sign-in](STEP1-2.md), including the web app's .NET User Secrets in development.
- On each five-minute cycle, obtain an application access token with the OAuth client credentials grant. Use it for one authenticated EU Titles Index request (`GET /data/wow/title/index`) to verify that the token works. Start with `static-forever-eu` and verify the endpoint during implementation. [Battle.net Game Data API archive](https://back1ply.github.io/bnet-docs-backup/documentation/world-of-warcraft/game-data-apis.html)
- Keep tokens in memory for the current cycle. At the end of the attempt, discard the access token and any refresh token locally, even if the Titles Index check failed. Token cleanup requires no Battle.net revocation request.
- In `Core`, add an EF Core audit entity and migration. Each event records a UTC timestamp, an origin string, and a message string.
- Use `Importer` as the audit origin. Record when the importer requests a token, when it obtains a token, when token acquisition or Titles Index verification fails, and when it discards token material. Keep credentials and token values out of audit messages.
