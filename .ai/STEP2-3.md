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
   - Check for a matching `FileHash` on a successful `ImportedFile` row. Return `Duplicate` with that row's import date and filename when found. Retry files with only failed attempts and keep a separate row for each attempt.
   - Use `AuctioneerParser` to read the validated version and auction records. The parser already unescapes ropes and parses tuples.
   - Compute `LastScannedTimestamp` as the maximum `ScannedTimestamp` across all records, with `DateTime.UtcNow` as the fallback if entries have no valid timestamps.
   - Find or create factions by name. Save the `ImportedFile` row with `Succeeded = true`, the validated version, filename, hash, byte count, UTC import time, scan timestamps, and record count. A valid file with no entries succeeds with a count of zero and null scan timestamps.
   - Save the successful import row, new factions, and auction entries in one transaction. Recheck for duplicates inside the write transaction to handle concurrent imports. Insert entries in batches of 2,000 with `ChangeTracker.AutoDetectChangesEnabled = false`. Set `Price` to the buyout price when positive, or the minimum bid otherwise.
   - On failure, roll back any partial import writes and save an `ImportedFile` row with `Succeeded = false`, `RecordsImported = 0`, null scan timestamps, and the available file metadata. Store the SHA-256 hash and byte count for the data received even when the stream faults or is cancelled mid-read. Leave the hash null if the attempt fails before reading any bytes. Use a separate timeout for saving the failed row so an upload cancellation does not also cancel that write.
   - After recording a failure, propagate the original exception, including `UnsupportedScanVersionException` and `InvalidDataException`. Preserve its diagnostic context so the presentation layer can formulate an appropriate user-facing message per [CONTEXT.md](CONTEXT.md).

4. **Update `Program.cs`** (UPDATE)
   Register the service with `services.AddScoped<IScanImportService, ScanImportService>()`.

### Automated Tests

Add `AutoTest/ScanImportServiceTests.cs` using SQLite. Cover successful imports, successful empty imports, and duplicate detection against a successful row. Verify that repeated malformed, unsupported, and interrupted uploads record separate failed attempts with the hash of the bytes received and propagate the original exception. Include interruption by both a stream error and cancellation. Verify that a failure during batch insertion rolls back partial entries and leaves a failed attempt row with the complete hash.
