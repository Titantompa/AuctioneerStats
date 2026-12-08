# Step 2.3: Implement Import Service

## Goal
Create the `ScanImportService` that handles file upload, duplicate detection via SHA-256, Lua parsing, and bulk database insertion with proper transaction management.

## Deliverables

### Files to Create

1. **`Services/Models/ImportResult.cs`** (NEW)
   DTO for import operation results:
   - `IsDuplicate`: bool
   - `DuplicateInfo?`: DuplicateFileDetails if duplicate, else null
     - `OriginalImportedAt`: DateTime when original was imported
     - `OriginalFileName`: Original filename
   - `ImportStatus`: enum (Success|Duplicate)
   - `RecordsImported`: int
   - `RecordsDropped`: int (parsed zero-buyout entries skipped during a successful import)

2. **`Services/Models/DuplicateFileDetails.cs`** (NEW)
   Nested DTO for duplicate file information:
   - `OriginalImportedAt`: DateTime
   - `OriginalFileName`: string

3. **`Services/ScanImportService.cs`** (NEW)
   
   Interface:
   ```csharp
   public interface IScanImportService
   {
       Task<ImportResult> ImportFileAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default);
   }
   ```
   
   Implementation requirements:
   - Inject `IDbContextFactory<AppDbContext>` (scoped/transient service)
   - Compute SHA-256 incrementally while reading upload bytes. Buffer the upload in a temporary file so the parser can reread those bytes, including for non-seekable upload streams.
   - Check for a matching `FileHash` on a successful `ImportedFile` row. Return `Duplicate` with that row's import date and filename and zero for both entry counts when found. Retry files with only failed attempts and keep a separate row for each attempt.
   - Use `AuctioneerParser` to read the validated version and auction records. The parser already unescapes ropes and parses tuples.
   - Drop records with `BuyoutPrice == 0` before creating auction entries or factions. Count these records in `RecordsDropped` and skip logging them.
   - Compute `LastScannedTimestamp` as the maximum `ScannedTimestamp` across all parsed records, including those with no buyout.
   - Find or create factions by name for entries being imported. Save the `ImportedFile` row with `Succeeded = true`, the validated version, filename, hash, byte count, UTC import time, scan timestamps, and the number of entries saved. A valid file with only zero-buyout entries succeeds with zero imports and preserves the scan timestamps. A valid file with no parsed entries succeeds with both counts zero and null scan timestamps.
   - Save the successful import row, new factions, and auction entries in one transaction. Recheck for duplicates inside the write transaction to handle concurrent imports. Process up to 2,000 entries per progress update and write them using parameterized multi-row SQLite inserts sized to the parameter limit. Set `Price` to `BuyoutPrice`.
   - On failure, roll back any partial import writes and save an `ImportedFile` row with `Succeeded = false`, `RecordsImported = 0`, null scan timestamps, and the available file metadata. Store the SHA-256 hash and byte count for the data received even when the stream faults or is cancelled mid-read. Leave the hash null if the attempt fails before reading any bytes. Use a separate timeout for saving the failed row so an upload cancellation does not also cancel that write.
   - After recording a failure, propagate the original exception, including `UnsupportedScanVersionException` and `InvalidDataException`. Preserve its diagnostic context so the presentation layer can formulate an appropriate user-facing message per [CONTEXT.md](CONTEXT.md).

4. **Update `Program.cs`** (UPDATE)
   Register the service with `services.AddScoped<IScanImportService, ScanImportService>()`.

### Automated Tests

Add `AutoTest/ScanImportServiceTests.cs` using SQLite. Cover scans with mixed buyouts, scans with only zero buyouts, empty scans, and duplicate detection against a successful row. Verify both result counts and that only imported entries contribute to the persisted count. Verify that repeated malformed, unsupported, and interrupted uploads record separate failed attempts with the hash of the bytes received and propagate the original exception. Include interruption by both a stream error and cancellation. Verify that a failure during batch insertion rolls back partial entries and leaves a failed attempt row with the complete hash.
