# Step 1.2 — Battle.net Login and Account Management

## Goal

Add Battle.net OAuth sign-in to the Blazor web app and use guild membership to control access.

## Requirements

- Add Battle.net OAuth sign-in to `WoWAHStats` using the single Battle.net OAuth client registration shared with the importer. Request the `wow.profile` scope to access the signed-in user's WoW characters. [Battle.net OAuth guide archive](https://back1ply.github.io/bnet-docs-backup/documentation/guides/using-oauth/index.html)
- Read the shared OAuth registration from the web app's `ClientID` and `ClientSecret` configuration keys, supplied by .NET User Secrets in development. A complete `BattleNet:ClientId` and `BattleNet:ClientSecret` pair takes precedence.
- Require sign-in and verified guild membership to access the dashboard, account page, and all other application features and data. Unauthenticated users can access the sign-in flow, its privacy policy, and the assets needed to render it.
- Handle the OAuth callback at `/oauth2redirect`. In deployment, nginx terminates HTTPS and forwards requests to the app over HTTP. Use the browser-facing HTTPS URL as the registered redirect URI and honor the scheme forwarded by the trusted proxy. Register `http://localhost:5070/oauth2redirect` for manual local testing. The Battle.net developer portal accepts both HTTP and HTTPS URI schemes in its registration form.
- On every login, check the account's WoW: Forever characters in the regions represented in `BattleNet:AllowedGuilds`. Grant access if any character belongs to a configured guild. Identify each guild in `WoWAHStats/appsettings.json` by all three fields: `Region`, `RulesetId`, and `Slug`. The initial entry is `eu`, `15` (Roleplay PvP), and `moonglade-tea-co`.
- Use the signed-in account profile (`/profile/user/wow`) once per configured region and match its character IDs against the configured guild rosters after checking each guild's ruleset. Public per-character profiles are optional API data and are unnecessary for verification.
- If an account summary is unavailable and no other region confirms eligibility, deny access with the standard verification-unavailable message and allow a later retry.
- After a successful sign-in, keep the user's Battle.net access token and the UTC time of the last successful guild check in a server-side, in-memory store keyed by the local session ID. The browser cookie carries the protected local session ID. Keep the token out of cookies, persistent storage, and logs, and discard any refresh token returned.
- Before serving the first protected request at least 15 minutes after the last successful guild check, recheck guild membership using the stored access token. Apply this to protected operations on an existing Blazor circuit as well as HTTP requests. Let concurrent calls for the same session share the check. Advance the last successful check time only when membership is confirmed. Idle sessions trigger no checks.
- If a recheck confirms the user no longer qualifies, end the session and remove its token. If Battle.net is temporarily unavailable, deny the protected call and allow a later call to retry. Require a new sign-in if the token is expired, rejected, or missing, including after an app restart.
- Session revocation leaves the existing local account available for later sign-in or deletion.
- Use the Battle.net token response's `expires_in` to calculate the access token's expiry. Use that deadline for both the local cookie and the in-memory session entry. Check the deadline on every protected call, including calls on an existing Blazor circuit. Remove the in-memory token on expiry, sign-out, or account deletion. Require a new sign-in and guild membership check after expiry.
- Use the `BattleNetUser` entity from [Step 1.1](STEP1-1.md). Derive its `Id` from a stable keyed hash of the Battle.net identity and use that key as the reference for future user settings and configuration. Read the dedicated secret from `BattleNet:UserIdHashSecret`, declared in both web app appsettings files. Set a deployment-specific secret before the first deployed sign-in and keep it stable for the lifetime of those account IDs. Discard raw Battle.net identifiers and profile data after each verification. Persist only the derived key as account data for this step.
- Create the local account row only after successful guild verification. A rejected sign-in creates no row.
- Add an account page where signed-in users can delete their own local web app account. Delete all stored data associated with the account, invalidate all of its sessions and open Blazor circuits, and discard their access tokens across devices. Purge any state retained to enforce invalidation once it is no longer needed. A user who still meets the guild requirement can sign in later and create a fresh account.
- Provide a Sign out button in the main menu bar. Submit sign-out with an antiforgery-protected POST, revoke the current session, and return the user to the sign-in screen.
- Show the following privacy policy on the public sign-in screen before the user authorizes the app. Use the same policy text on `/privacy` after sign-in.

  > We use your Battle.net account information to verify guild membership at sign-in and periodically while you use WoW AH Stats. We keep your Battle.net access token in server memory for your session and discard your Battle.net identifiers and profile information after each check. We store a pseudonymous key to recognize your account on future sign-ins. You can delete your WoW AH Stats account from your account page.

## WoW: Forever API Verification

WoW: Forever uses rulesets where Retail uses realms. Build the profile namespace as `profile-forever-{region}` and use the matching regional API host. Verify the account character list, guild membership lookup, and ruleset ID during implementation. The community report identifies EU Roleplay PvP as ruleset `15` and lists the observed static build as `1.60.1_70399`. [WoW: Forever API observations](https://us.forums.blizzard.com/en/blizzard/t/wow-forever-api-what-works-so-far-plus-a-ts-client/60334)

Disabling Community Sites and Apps can hide public character profiles while guild rosters still list the characters. Guild verification uses the signed-in account summary and guild roster, so the public character endpoint and its privacy-related 404 are outside the sign-in flow. [Battle.net API report](https://us.forums.blizzard.com/en/blizzard/t/wow-forever-api-character-profile-returns-http-404/60709)

Use `WebApplicationFactory<Program>` to seed a synthetic user and local session from the integration test project. Exercise protected workflows through the app's normal cookie and session validation and use simulated Battle.net responses for OAuth callback and guild recheck tests. Keep synthetic sign-in setup confined to the test host. Live verification requires a manual sign-in.
