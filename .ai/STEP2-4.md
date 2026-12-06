# Step 2.4: Build Upload Page UI

## Goal
Create the `/upload` Blazor page with file selection, progress indicators, duplicate warnings, success summary, and recent uploads table.

## Deliverables

### Files to Create

1. **`Components/Pages/Upload.razor`** (NEW)
   
   Render mode: `@rendermode InteractiveServer`
   
   UI Components:
   
   - File selection:
     - `<InputFile>` with `accept=".lua"` and `maxAllowedSize = 100 * 1024 * 1024`
     - Upload progress indicator
   
   - States to handle:
     - **Empty/Idle**: Show file selection input
     - **Uploading**: Progress bar, spinner
     - **Parsing**: Parsing status text
     - **Importing**: Import status text
     - **Success**: Display success summary card + recent uploads table
     - **Duplicate File Warning**: Amber banner with original import date and filename
     - **Error**: Error message display
   
   - Success Summary Card:
     - Faction(s): e.g., `"_Alliance"`, `"_Neutral"`
     - Scan timestamp: Display `LatestScannedAt` in the user's local timezone.
     - Auction entries imported and entries dropped for having no buyout, from `RecordsImported` and `RecordsDropped`
     - Elapsed time
   
   - Recent Uploads Table (last 10 files):
     - Columns: Filename, Hash prefix (first 8 chars), Imported At, Records Count
   
   - Convert all displayed timestamps, including the duplicate import date and the Imported At column, at render time. Label the UTC fallback when the browser timezone is unavailable.

   - Styling:
     - Dark theme: `bg-slate-900` canvas, `border-slate-800`
     - Accent: `amber-400/500`
     - Numeric data: `tabular-nums`

2. **Update `Program.cs`** (if needed)
   Ensure Razor components are registered for routing

### Blazor State Management

Consider using `StateHasChanged()` after parsing completes to update UI with new results.

### Empty vs Data State

The page should display different UI based on whether `ImportedFiles` has data:
- Empty: Show file upload prompt
- Has data: Display recent uploads table at bottom
