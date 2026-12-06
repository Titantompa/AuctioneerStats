# Step 2.2: Implement Lua Parser Service

## Goal
Create a pure C# streaming parser for `Auc-ScanData.lua` that extracts auction data from the nested Lua tuple arrays in the `ropes` format without external Lua dependencies.

## Deliverables

### Files to Create/Update

1. **`Models/ParsedAuctionRecord.cs`** (NEW)
   
   DTO to hold parsed records with all extracted fields:
   - `ItemLink`
   - `ItemId`, `ItemLevel`, `ItemType`, `ItemSubType`
   - `ScannedTimestamp` (UTC `DateTime` parsed from the Unix epoch seconds at index 8)
   - `ItemName` (index 9)
   - `Quantity` (stack size, index 11)
   - `BuyoutPrice` (index 17)
   - `SellerName` (if string/non-nil, otherwise null)
   - `RawJsonTuple` (the original tuple string, stored for debugging)

2. **`Services/AuctioneerParser.cs`** (NEW)

3. **`Data/Entities/ImportedFile.cs` and EF Core schema** (UPDATE)

   Add a `FileVersion` property and SQLite column for the validated version read from the scan file. Store the version for every successful import and leave it null when validation was unavailable for a failed attempt. Include an EF Core migration under the [database replacement policy](CONTEXT.md#database-replacement-policy).

Reference the `.ai/ROPES_FORMAT.md` file regarding the structure of the scan data files.

### Parser Implementation Requirements

- The first field in the top-level `AucScanData` table, `["Version"]`, holds the file version. Read and validate it before parsing the faction ropes. The only supported version is `1.4`.
- Throw `UnsupportedScanVersionException` for a well-formed version other than `1.4`. Set its public, get-only `string DetectedVersion` property to the version parsed from `AucScanData["Version"]` so the importer can report the actual value.
- Throw `InvalidDataException` when the version field is missing or malformed. Version validation applies even when the parser is configured to skip malformed records.
- Return the validated version as file-level metadata alongside the parsed records so the importer can persist it on `ImportedFile`, including when the scan contains zero auction records.
- Navigate: `AucScanData` -> `scans` -> `[faction]` -> `ropes`
- Use **string manipulation approach** (regex/substring), not state machine
- Unescape Lua strings: `\"`, `\\`, `\n`, `\t`, `\r`, `\uXXXX` Unicode escapes, and other full Lua escape sequences
- Parse each scan data record `{ ... },` into `ParsedAuctionRecord`
- Require all 27 tuple positions and ignore the value at position 15.
- Extract fields to C# native types
  - `ItemId` (int)
  - `ItemLink` (string)
  - `ItemLevel` (int)
  - `ItemType` (int)
  - `ItemSubType` (int)
  - `ScannedTimestamp` (UTC `DateTime` from `DateTimeOffset.FromUnixTimeSeconds(unixTimestamp).UtcDateTime`)
  - `ItemName` (string)
  - `Quantity` (stack size)
  - `BuyoutPrice` (copper)
  - `SellerName` (if string/non-nil, otherwise null)
- Handle Lua values safely:
  - `nil` → null/zero defaults
  - `true`, `false` → bool
  - Numbers → parse to appropriate C# type
  - Escaped strings → unescape before parsing
- **Fail Fast Default**: Throw `InvalidDataException` on malformed data or missing fields (default behavior)
- Include logging capability via injected `ILogger<AuctioneerParser>` for warnings when skipping malformed records

### Performance & Edge Cases

- Buffer entire Lua file in memory — performance not constrained by memory
- Process each rope sequentially from the ropes array
- On malformed tuple: throw `InvalidDataException` (default) or log warning and skip based on flag
- Don't crash on trailing commas or missing fields unless validation is strict

### Helper Methods

Implement:
- `UnescapeLuaString(string)` - handles all Lua escapes: `\"`, `\\`, `\n`, `\t`, `\r`, `\uXXXX`
- `ParseLuaTuple(string tuple)` - parses a single `{...}` tuple into DTO

### Service Registration

Register `AuctioneerParser` in `Program.cs` as a scoped service with `ILogger<AuctioneerParser>` injection.
