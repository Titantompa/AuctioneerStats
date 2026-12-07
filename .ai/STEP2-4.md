# Step 2.4: Add Dashboard and Upload Page Imports

## Goal
Add a drag-and-drop upload area near the top of the dashboard (`/`). Users can drop multiple scan files to start importing immediately and see each result on the same page. Provide the same upload controls on `/upload` alongside recent upload history.

## Deliverables

1. Update `Components/Pages/Home.razor` to replace the upload-link card with the shared upload component. Keep the drop zone visible when the dashboard has no imports and after imports exist.
2. Create `Components/Pages/Upload.razor` at `/upload`. Render the same upload component and show the 10 most recent `ImportedFiles` below it when history exists. Include Filename, Hash prefix (first eight characters, when available), Imported At, and Records Count. Refresh the table after a batch finishes on this page.
3. Create the shared upload component under `Components/Shared/` with `@rendermode InteractiveServer`.

### File Selection and Import

- Provide a drop zone and a visible **Choose files** control for keyboard and touch users. Use `<InputFile>` with `multiple` and `accept=".lua"` for the chooser. Dropping and choosing files use the same validation and import flow.
- Start immediately after a drop or selection. Process one file at a time in the order supplied by the browser. Validate the `.lua` extension and the 100 MiB size limit per file, then stream each valid file to `IScanImportService.ImportFileAsync`. Apply the same size limit to `OpenReadStream` (`100 * 1024 * 1024` bytes).
- Show the current filename, its position in the batch, and its progress during upload, parsing, and import. Keep each completed file's result visible as the batch runs. Continue to the next file after a duplicate, validation error, or recoverable import failure.
- Disable both drop and file selection while a batch is active. Re-enable both when the batch finishes.

### Results and Styling

- For each successful file, show its imported factions, `LatestScannedAt` when available, `RecordsImported`, `RecordsDropped` for entries with no buyout, and elapsed time.
- For each duplicate, show an amber warning with the original filename and import date. For each failure, show a message beside the affected filename.
- Convert the success timestamp, duplicate import date, and Imported At column to the browser's timezone at render time. Label the UTC fallback when the browser timezone is unavailable.
- Use the existing dark theme and amber accent. Apply `tabular-nums` to numeric data.

### Acceptance Checks

- From the dashboard, drop a batch containing a new valid scan, a previously imported scan, an invalid file, and a second new valid scan, in that order. Verify that processing starts immediately, results appear in order, and the batch continues through the final successful import without leaving the dashboard.
- Repeat with **Choose files** and fresh valid scans. Verify the per-file size limit with an oversized `.lua` file and confirm that file selection is available again after the batch.
- Open `/upload`, verify that recent imports are listed, and run another batch to confirm that the history refreshes. Return to the dashboard and verify that the drop zone is still visible.
