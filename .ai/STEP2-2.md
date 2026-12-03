# Step 2.2: Implement Lua Parser Service

## Goal
Create a pure C# streaming parser for `Auc-ScanData.lua` that extracts auction data from the nested Lua tuple arrays in the `ropes` format without external Lua dependencies.

## Deliverables

### Files to Create

1. **`Services/AuctioneerParser.cs`** (NEW)

   Parse the following structure:
   ```csharp
   AucScanData = {
     scans = {
       ["AllianceHordeNeutral"] = {
         ropes = {
           "return { ... },",  -- each rope is a string
         }
       }
     }
   }
   ```

2. **`Services/Models/ParsedAuctionRecord.cs`** (NEW)
   
   DTO to hold parsed records with all extracted fields:
   - `ItemId`, `ItemLevel`, `ItemType`, `ItemSubType`
   - `Price` (base price in copper, index 6)
   - `FirstSeenTimestamp` (index 8, Unix epoch seconds)
   - `ItemName` (index 9)
   - `Quantity` (stack size, index 11)
   - `MinBid`, `BuyoutPrice`
   - `SellerName` (if string/non-nil)

### Parser Implementation Requirements

- Navigate: `AucScanData` -> `scans` -> `[faction]` -> `ropes`
- Each rope element is a Lua string starting with `"return {"` containing nested tuples
- Use **string manipulation approach** (regex/substring), not state machine
- Unescape Lua strings: `\"`, `\\`, `\n`, `\t`, `\r`, `\uXXXX` Unicode escapes, and other full Lua escape sequences
- Strip wrapper: each rope tuple string wraps as `"return {" ... "}` — strip before parsing inner tuple
- Parse each tuple `{ ... },` into `ParsedAuctionRecord`
- Extract fields by **Lua 1-based array indices** (converted to C# 0-based):
  - Index 1 → `ItemLink` string, then extract numeric `ItemId` from `item:(\d+)`
  - Index 2 → `ItemLevel` (int)
  - Index 3 → `ItemType` (e.g., "Trade Goods", "Consumable")
  - Index 4 → `ItemSubType` (e.g., "Cloth", "Herb")
  - Index 6 → `Price` (copper)
  - Index 8 → `FirstSeenTimestamp` (Unix epoch seconds) → converted to plain `DateTime` (UTC, no timezone info per convention)
  - Index 9 → `ItemName` (string)
  - Index 11 → `Quantity` (stack size)
  - Index 14 → `MinBid` (copper)
  - Index 16 → `BuyoutPrice` (copper)
  - Index 20 → `SellerName` (if string/non-nil, otherwise null)
- Handle Lua values safely:
  - `nil` → null/zero defaults
  - `true`, `false` → bool
  - Numbers → parse to appropriate C# type
  - Escaped strings → unescape before parsing
- **Fail Fast Default**: Include a flag (e.g., `ThrowOnMalformed = true`) that:
  - Throws exception on malformed data or missing fields when enabled (default)
  - Skips malformed records and logs warning when disabled

### Performance & Edge Cases

- Buffer entire Lua file in memory — performance not constrained by memory
- Process each rope sequentially from the ropes array
- On malformed tuple: either throw (default) or skip with warning based on flag
- Don't crash on trailing commas or missing fields unless `ThrowOnMalformed = true`

### Helper Methods

Implement:
- `UnescapeLuaString(string)` - handles all Lua escapes: `\"`, `\\`, `\n`, `\t`, `\r`, `\uXXXX`
- `ParseLuaTuple(string tuple)` - parses a single `{...}` tuple into DTO
- `ExtractItemIdFromLink(string itemLink)` - regex to get numeric ID from `"item:(\d+)"`
