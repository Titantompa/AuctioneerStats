# Step 2.5: Wire Up KPIs to Real Data

## Goal
Replace placeholder numbers in the UI shell (`MainLayout.razor`) and home page (`Home.razor`) with real queries from the database.

## Deliverables

### Files to Update

1. **`Components/Layout/MainLayout.razor`** (UPDATE)
   
   Top navbar pill should show:
   - Latest scan timestamp: Query `AuctionEntries`, get `MAX(ScannedTimestamp)` as a nullable UTC `DateTime`
   - Convert to the user's local timezone before formatting. Label the UTC fallback when the browser timezone is unavailable, and show `"Never"` if no scans exist.
   
2. **`Components/Pages/Home.razor`** (UPDATE)
   
   KPI Cards should display real data:
   - **Tracked Items**: `context.AuctionEntries.Select(e => e.ItemId).Distinct().Count()` → distinct count via `.Distinct()`, default 0 if empty
   - **Imported Scans**: `context.ImportedFiles.Count()`, default 0
   - **Factions**: Distinct faction values from `AuctionEntries.FactionId` joined to `Factions.Name`
   
3. **Dashboard Upload Area**
   - Keep the [Step 2.4 drop zone](STEP2-4.md) visible on the dashboard whether or not `ImportedFiles` has rows.

4. **Per-File Metric Refresh**
   - After each file finishes processing, automatically refresh the dashboard KPI cards and the shared Last Scan badge from the database on the current page. Make the completed file's changes visible before processing the next file in the batch.
   - Use the persisted outcome for every file. A failed import recorded in `ImportedFiles` increases Imported Scans. A duplicate or validation failure that creates no row leaves the metrics at their current values.
   - On `/upload`, refresh the Last Scan badge after each file and the recent uploads table at the end of the batch as specified in [Step 2.4](STEP2-4.md).

### Query Implementation Pattern

```csharp
// Inject IDbContextFactory<AppDbContext> in Home.razor @code block

protected override async Task ParametersChanged()
{
    // Initialize database
    _ = context;
}

private static string FormatLatestScan(DateTime? latestScanUtc, TimeZoneInfo? browserTimeZone)
{
    if (latestScanUtc is not DateTime timestamp)
    {
        return "Never";
    }

    return browserTimeZone is null || browserTimeZone.Equals(TimeZoneInfo.Utc)
        ? timestamp.ToString("yyyy-MM-dd HH:mm 'UTC'")
        : TimeZoneInfo.ConvertTimeFromUtc(timestamp, browserTimeZone).ToString("yyyy-MM-dd HH:mm");
}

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

### Acceptance Check

- Upload two new scans in one dashboard batch, with the second scan adding a new item and a newer scan timestamp. Verify that the first file's counts and Last Scan timestamp appear while the batch is still active, then verify that the second file's outcome updates the counts and badge again.
