# Step 2.2: Implement Lua Parser Service

## Goal
Create a pure C# streaming parser for `Auc-ScanData.lua` that extracts auction data from the nested Lua tuple arrays in the `ropes` format without external Lua dependencies.

## Deliverables

### Files to Create/Update

1. **`Models/ParsedAuctionRecord.cs`** (NEW)
   
   DTO to hold parsed records with all extracted fields:
   - `ItemLink`
   - `ItemId`, `ItemLevel`, `ItemType`, `ItemSubType`
   - `Price` (base price in copper, index 6)
   - `FirstSeenTimestamp` (index 8, Unix epoch seconds as long)
   - `ItemName` (index 9)
   - `Quantity` (stack size, index 11)
   - `MinBid`, `BuyoutPrice`
   - `SellerName` (if string/non-nil, otherwise null)
   - `RawJsonTuple` (the original tuple string, stored for debugging)

2. **`Services/AuctioneerParser.cs`** (NEW)

Reference the `.ai/ROPES_FORMAT.md` file regarding the structure of the scan data files.

### Parser Implementation Requirements

- Navigate: `AucScanData` -> `scans` -> `[faction]` -> `ropes`
- Use **string manipulation approach** (regex/substring), not state machine
- Unescape Lua strings: `\"`, `\\`, `\n`, `\t`, `\r`, `\uXXXX` Unicode escapes, and other full Lua escape sequences
- Parse each scan data record `{ ... },` into `ParsedAuctionRecord`
- Extract fields to C# native types
  - `ItemId` (int)
  - `ItemLink` (string)
  - `ItemLevel` (int)
  - `ItemType` (e.g., "Trade Goods", "Consumable")
  - `ItemSubType` (e.g., "Cloth", "Herb")
  - `Price` (copper)
  - `FirstSeenTimestamp` (Unix epoch seconds as long, stored as-is for debugging)
  - `ItemName` (string)
  - `Quantity` (stack size)
  - `MinBid` (copper)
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
