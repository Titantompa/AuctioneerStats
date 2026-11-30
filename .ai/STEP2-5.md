# Step 2.5: Wire Up KPIs to Real Data

## Goal
Replace placeholder numbers in the UI shell (`MainLayout.razor`) and home page (`Home.razor`) with real queries from the database.

## Deliverables

### Files to Update

1. **`Components/Layout/MainLayout.razor`** (UPDATE)
   
   Top navbar pill should show:
   - Latest scan timestamp: Query `AuctionEntries`, get `MAX(LastScannedTimestamp)`
   - Format as: `"yyyy-MM-dd HH:mm UTC"` or `"Never"` if no scans exist
   
2. **`Components/Pages/Home.razor`** (UPDATE)
   
   KPI Cards should display real data:
   - **Tracked Items**: `context.AuctionEntries.Count(e => e.ItemId)` → distinct count via `.Distinct(e => e.ItemId).Count()` or SQL projection, default 0 if empty
   - **Imported Scans**: `context.ImportedFiles.Count()`, default 0
   - **Factions**: Distinct faction values from `AuctionEntries.FactionId` joined to `Factions.Name`
   
3. **Empty vs Data State Logic**
   - When `ImportedFiles` is empty: Show upload prompt card
   - When data exists: Replace prompt with single "Upload Another Scan" button

### Query Implementation Pattern

```csharp
// Inject IDbContextFactory<AppDbContext> in Home.razor @code block

protected override async Task ParametersChanged()
{
    // Initialize database
    _ = context;
}

private string LatestScanTimestamp =>
    context?.Database.AuctionEntries
        .Select(e => e.LastScannedTimestamp)
        .Max() == 0 
        ? "Never"
        : DateTimeOffset.FromUnixTimeSeconds(context.Database.AuctionEntries.Max(e => e.LastScannedTimestamp)).DateTime.ToString("yyyy-MM-dd HH:mm UTC");

private int DistinctItemIds => context?.Database.AuctionEntries.Select(e => e.ItemId).Distinct().Count() ?? 0;

private int ImportedFilesCount => context?.Database.ImportedFiles.Count() ?? 0;

private List<string> FactionsList => 
    context?.Database.AuctionEntries
        .Include(e => e.Faction)
        .Select(e => e.Faction.Name)
        .Distinct()
        .ToList();
```

### Styling Consistency

- Dark mode: `bg-slate-900` for cards, `border-slate-800` for borders
- Use `tabular-nums` on all numeric displays
- Amber accent for highlights
