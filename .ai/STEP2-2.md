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
- Unescape Lua strings: `\"`, `\\`, `\n`
- Parse each tuple `{ ... },` into `ParsedAuctionRecord`
- Extract fields by array index (0-based in C#):
  - Index 1 → `ItemLink` string, then extract numeric `ItemId` from `item:(\d+)`
  - Index 2 → `ItemLevel` (int)
  - Index 3 → `ItemType` (e.g., "Trade Goods", "Consumable")
  - Index 4 → `ItemSubType` (e.g., "Cloth", "Herb")
  - Index 6 → `Price` (copper)
  - Index 8 → `FirstSeenTimestamp` (Unix epoch seconds)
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
- Don't crash on malformed or trailing commas in Lua arrays

### Helper Methods

Consider implementing:
- `UnescapeLuaString(string)` - handles `\"`, `\\`, `\n` escapes
- `ParseLuaTuple(string tuple)` - parses a single `{...}` tuple into DTO
- `ExtractItemIdFromLink(string itemLink)` - regex to get numeric ID from `"item:(\d+)"`
