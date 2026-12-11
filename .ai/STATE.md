# Project State
> **Instructions for AI:** Update this file at the end of every step. Keep descriptions terse and factual. Remove obsolete items. Do not include full code blocks here—only schemas, signatures, routes, and config keys. Be specific about which `.ai/STEP*.md` file has been completed!

## 1. Current Status
- **Last Completed Step:** None (Pre-initialization)
- **Solution / Project Name:** `WoWAHStats`
- **Build & Run Status:** Not yet scaffolded

## 2. Configuration (`appsettings.json`)
- `BattleNet:AllowedGuilds` – Guild identities configured by `Region`, `RulesetId`, and `Slug`. The initial entry is EU ruleset `15`, `moonglade-tea-co`. The login flow will consume this list in Step 1.1.
- `ConnectionStrings:DefaultConnection` – *(Planned: SQLite path)*
- `Storage:DataDirectory` – *(Planned: `./data` in Dev, `/var/lib/[appname]` in Prod)*

## 3. Database Schema (`AppDbContext`)
*No entities created yet.*
<!-- Format once added:
- **EntityName** (`TableName`): `Id (int, PK)`, `Name (string)`, `CreatedAt (DateTime)`
-->

## 4. Services & Background Workers
*No services registered yet.*
<!-- Format once added:
- `IServiceName` -> `ServiceName` (Lifetime): Brief purpose & key method signatures
-->

## 5. UI Pages & Routes (`/Components/Pages`)
*No pages created yet.*
<!-- Format once added:
- `/route` (`PageName.razor`, RenderMode: Static/InteractiveServer): Brief description
-->

## 6. Key Files & Folder Map
*Not yet scaffolded.*
<!-- Format once added:
- `Program.cs` – Host setup, systemd, ForwardedHeaders, DB init
- `Data/AppDbContext.cs` – EF Core context
-->

## 7. Known Constraints / Pending Decisions
- [x] Final app name: `WoWAHStats`
- [x] ASP.NET Core Identity authentication: Skip for MVP (add in later step)
- [x] Step 1 scope: scaffolding + vanilla CSS shell with **empty** AppDbContext (no entities yet, KPIs hardcoded to 0)
