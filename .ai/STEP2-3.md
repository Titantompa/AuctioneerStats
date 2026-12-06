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
   - `ImportStatus`: enum (Success|Duplicate|Error)
   - `RecordsImported`: int
   - `ErrorMessage?`: string

2. **`Services/Models/DuplicateFileDetails.cs`** (NEW)
   Nested DTO for duplicate file information:
   - `OriginalImportedAt`: DateTime
   - `OriginalFileName`: string

3. **`Services/ScanImportService.cs`** (NEW)
   
   Interface:
   ```csharp
   public interface IScanImportService
   {
       Task<ImportResult> ImportFileAsync(Stream fileStream, string fileName);
   }
   ```
   
   Implementation requirements:
   - Inject `IDbContextFactory<AppDbContext>` (scoped/transient service)
   - Compute SHA-256 hash of uploaded stream first
   - Query `ImportedFiles` for existing `FileHash` duplicate
   - If duplicate exists, return immediate result with original import date and filename
   - If not duplicate, parse stream using `AuctioneerParser`:
     - Read the validated file version from the parser result alongside the auction records.
     - Call `UnescapeLuaString()` on each rope
     - Parse each tuple into `ParsedAuctionRecord`
     - Extract all fields including computed `LastScannedTimestamp`
   - Catch `UnsupportedScanVersionException` and return `ImportStatus.Error` with `RecordsImported = 0` before any database writes. Build the client-facing `ErrorMessage` from the caught exception's `DetectedVersion` property using `$"Scan file version {exception.DetectedVersion} is unsupported. Only version 1.4 is supported."`.
   - Compute `LastScannedTimestamp` as MAX(`ScannedTimestamp`) across all records, or default to `DateTime.UtcNow` if no valid timestamps
   - For each record:
     - Upsert `Faction` by `Name` (find existing or create new)
   - Insert `ImportedFile` row with `ImportedAt = DateTime.UtcNow`, the `RecordsImported` count, and `FileVersion` set to the validated version returned by the parser.
   - Bulk-insert `AuctionEntry` records in batches of 2,000:
     - Use `ChangeTracker.AutoDetectChangesEnabled = false` for performance
     - Wrap batch inserts in transaction

4. **Update `Program.cs`** (UPDATE)
   Register services:
   - `services.ScanImportService` → `services.ScanImportService()` (scoped or transient)
   - If using interface pattern, register as `services.AddScoped<IScanImportService, ScanImportService>()`

### Batch Insert Strategy

For SQLite throughput optimization:
```csharp
context.ChangeTracker.AutoDetectChangesEnabled = false;
var batch = new List<AuctionEntry>();

foreach (record in records)
{
    var faction = await context.Factions.FindAsync(record.FactionId);
    // create AuctionEntry...
    batch.Add(entry);
    
    if (batch.Count == 2000)
    {
        await context.AuctionEntries.AddRangeAsync(batch);
        await context.SaveChangesAsync();
        batch.Clear();
    }
}

if (batch.Count > 0)
{
    await context.AuctionEntries.AddRangeAsync(batch);
    await context.SaveChangesAsync();
}
```
