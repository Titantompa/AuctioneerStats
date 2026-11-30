# Step 2b: Auctioneer Lua Parser Service

## Goal
Create `Services/AuctioneerParser.cs` — a pure C# parser for WoW 3.3.5a Auctioneer `Auc-ScanData.lua` files in the `ropes` format, with no external dependencies (no NLua or MoonSharp).

## Parsing Strategy
1. Navigate to `AucScanData.scans[_faction].ropes[]` array
2. Each rope element is a Lua string literal starting with `"return {"` containing nested tuples `{ ... },`
3. Unescape Lua escapes (`\"`, `\\`, `\n`) using `Regex.Replace()` or manual escaping
4. Parse each tuple into `ParsedAuctionRecord` DTO

## ParsedAuctionRecord DTO Fields (from rope tuple indices):
| Index | Field          | Type   | Notes                                      |
|-------|----------------|--------|--------------------------------------------|
| 1     | ItemLink       | string | Extract `ItemId` via regex `item:(\d+)`   |
| 2     | ItemLevel      | int    |                                            |
| 3     | ItemType       | string | e.g., "Trade Goods", "Consumable"         |
| 4     | ItemSubType    | string | e.g., "Cloth", "Herb", "Flask"            |
| 6     | Price          | long   | Base/reference price in copper            |
| 8     | FirstSeenTimestamp | long | Unix epoch seconds                        |
| 9     | ItemName       | string |                                            |
| 11    | Quantity       | int    | Stack size                                |
| 14    | MinBid         | long   | Copper                                    |
| 16    | BuyoutPrice    | long   | Copper                                    |
| 20    | SellerName     | string?| null/nil if not present                   |

## Edge Cases to Handle
- `nil`, `true`, `false` values in rope tuples
- Malformed trailing commas inside tuples
- Escaped quotes and backslashes inside strings
- Empty or missing tuple indices (use defaults)

## Output Format (C# DTO)
```csharp
public record ParsedAuctionRecord(
    int ItemId,
    int ItemLevel,
    string ItemType,
    string ItemSubType,
    long Price,
    long FirstSeenTimestamp,
    string ItemName,
    int Quantity,
    long MinBid,
    long BuyoutPrice,
    string? SellerName
);
```

## Out of Scope
- No service composition (that's Step 2c)
- No UI page yet (that's Step 2d)

---
🤖 Generated with [Claude Code](https://claude.com/claude-code)
