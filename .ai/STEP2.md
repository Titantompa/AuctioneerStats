# Step 2: Database Schema, Lua Parser & Scan Upload (Sub-steps)

## Goal
Implement the SQLite database schema (`Faction`, `ImportedFile`, `AuctionEntry`), build a pure C# parser for WoW 3.3.5a Auctioneer `Auc-ScanData.lua` (`ropes` format), and create the `/upload` Blazor page with SHA-256 duplicate-file detection and bulk import.

## ⚡ Execution Strategy: Sub-step Breakdown
To minimize context usage and allow incremental review, Step 2 is split into four sub-steps:

| Sub-step | File | Description |
|----------|------|-------------|
| **STEP2a** | `.ai/STEP2a.md` | Database entities & migration command |
| **STEP2b** | `.ai/STEP2b.md` | Auctioneer Lua parser service (`AuctioneerParser.cs`) |
| **STEP2c** | `.ai/STEP2c.md` | Scan import service & registration (`ScanImportService.cs`, `Program.cs`) |
| **STEP2d** | `.ai/STEP2d.md` | Upload page UI + Dashboard KPI wiring |

## Sub-step Order of Execution
1. **Read current state:** Check `.ai/STATE.md` and `.ai/STEP1.md` to confirm baseline
2. **Implement STEP2a:** Create entities (`Faction`, `ImportedFile`, `AuctionEntry`) and update `AppDbContext.cs`, then run migration
3. **Update STATE.md** after Step 2a is complete
4. **Implement STEP2b:** Create `AuctioneerParser.cs`
5. **Update STATE.md** after Step 2b is complete
6. **Implement STEP2c:** Create `ScanImportService.cs` and wire into `Program.cs`
7. **Update STATE.md** after Step 2c is complete
8. **Implement STEP2d:** Create `/upload` page and wire Dashboard KPIs
9. **Update STATE.md** after Step 2d is complete

## Sub-step Summary (for quick reference)

### STEP2a: Database Schema & Migration
- Create `Data/Entities/Faction.cs`, `ImportedFile.cs`, `AuctionEntry.cs`
- Update `Data/AppDbContext.cs` with DbSet properties and Fluent API indexes
- Run `dotnet ef migrations add AddDatabaseSchema`

### STEP2b: Lua Parser Service
- Create `Services/AuctioneerParser.cs`
- Parse `ropes` array strings, unescape Lua escapes, extract tuple fields
- Return `List<ParsedAuctionRecord>` DTOs

### STEP2c: Scan Import Service
- Create `Services/ScanImportService.cs` with SHA-256 hashing and duplicate detection
- Bulk insert logic (2,000 rows/batch, WAL-friendly)
- Register as scoped service in `Program.cs`

### STEP2d: Upload UI & KPI Wiring
- Create `Components/Pages/Upload.razor` with file upload and success states
- Update `Home.razor` to query real data via `IDbContextFactory<AppDbContext>`
- Update `MainLayout.razor` for scan timestamp status pill

---
🤖 Generated with [Claude Code](https://claude.com/claude-code)
