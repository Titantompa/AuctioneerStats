# Step 2c: Scan Import Service & Program.cs Registration

## Goal
Create `Services/ScanImportService.cs` with SHA-256 duplicate detection and bulk import logic. Register in `Program.cs`.

## Responsibilities
1. Compute SHA-256 hash of uploaded stream
2. Check `ImportedFiles` for duplicate `FileHash` — return early if duplicate exists
3. Parse stream using `AuctioneerParser` (from Step 2b)
4. Calculate `LastScannedTimestamp` = max `FirstSeenTimestamp` across all records (or default to `DateTimeOffset.UtcNow`)
5. Upsert `Faction` rows (find by name or create new)
6. Insert `ImportedFile` row with `ImportedAt = DateTime.UtcNow`
7. Bulk-save `AuctionEntry` records in batches of 2,000 using `AutoDetectChangesEnabled = false`

## Method Signature
```csharp
public record ImportResult(
    bool IsDuplicate,
    string? DuplicateFileName,  // Only set if IsDuplicate == true
    int TotalRecordsParsed,
    int RecordsInserted,        // 0 if duplicate
    TimeSpan ElapsedTime
);

public Task<ImportResult> ImportFromFileAsync(Stream fileStream, string fileName, CancellationToken ct = default);
```

## Out of Scope
- No UI page yet (that's Step 2d)

---
🤖 Generated with [Claude Code](https://claude.com/claude-code)
