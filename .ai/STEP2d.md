# Step 2d: Upload Page UI & Dashboard KPI Wiring

## Goal
Create `/upload` Blazor page and wire up real KPI data to Home and MainLayout.

## Deliverables

### 1. Upload Page (`Components/Pages/Upload.razor`)
- `@rendermode InteractiveServer`
- `<InputFile>` with `maxAllowedSize = 100 * 1024 * 1024` (100 MB)
- States:
  - Idle: Show file selection UI
  - Uploading/Parsing/Importing: Progress indicator
  - Success: Summary card with Realm, Faction, timestamp, records imported, elapsed time
  - Duplicate: Amber warning banner showing original import date and filename
- Recent Uploads table (last 10 files): Filename, Hash prefix (8 chars), Imported At, Records Count

### 2. Home Dashboard KPI Wiring
- `Home.razor` — replace hardcoded `0` values with queries via injected `IDbContextFactory<AppDbContext>`:
  - **Tracked Items:** `context.AuctionEntries.Count(e => e.ItemId != null).Distinct()`
  - **Imported Scans:** `context.ImportedFiles.Count()`
  - **Faction(s):** `context.Factions.Select(f => f.Name)` (join through AuctionEntries)
- Empty-state vs data-state CTA logic

### 3. MainLayout KPI Pill
- Top navbar status pill: latest scan timestamp as `MAX(LastScannedTimestamp)` formatted to `yyyy-MM-dd HH:mm UTC` or `"Never"` if no scans

## Out of Scope
- No analytics/charts yet (Step 3+)

---
🤖 Generated with [Claude Code](https://claude.com/claude-code)
