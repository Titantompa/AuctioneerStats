# ScanData format

## Overview

Auction house scan records are saved in an array named `"ropes"`.

In the "ropes" array,  scanned records are stored in one or more batches as executable Lua strings, each entry is code that returns an array of scan entries.


```lua
["ropes"] = {
"return {{...}, {...}, ...}",
"return {{...}, {...}, ...}"
}
```

---

## Auction Record Schema

Each auction entry inside `"ropes"` is a **27-element positional Lua table**

| Index | Constant Name | Type in Forever | Example Value | Description |
| :--- | :--- | :--- | :--- | :--- |
| **1** | `LINK` | String | `"\|cnIQ1:\|Hitem:253667::::::::10:1490:::::::::\|h[Woolen Reagent Bag]\|h\|r"` | Modern WoW hyperlink containing the named quality color token and 19-field `itemString`. |
| **2** | `ILEVEL` | Integer | `15` | Item level (`0` if not applicable). |
| **3** | `ITYPE` | Integer | `1` | Numeric `Enum.ItemClass` ID (e.g., `1` = Container, `4` = Armor, `7` = Tradeskill). |
| **4** | `ISUB` | Integer | `11` | Numeric `ItemSubClass` ID (e.g., `11` = Reagent Bag, `3` = Leather, `7` = Metal & Stone). |
| **5** | `IEQUIP` | Integer / `nil` | `nil` | Encoded inventory equip slot ID, or `nil` for non-equippable items. |
| **6** | `PRICE` | Integer | `1` | Legacy effective price field; defaults to `1` copper placeholder on the modern AH API. |
| **7** | `TLEFT` | Integer | `4` | Time left band (`1` = Short, `2` = Medium, `3` = Long, `4` = Very Long). |
| **8** | `TIME` | Integer | `1795924718` | Unix timestamp when the auction listing was scanned. |
| **9** | `NAME` | String | `"Woolen Reagent Bag"` | Plain-text item name. |
| **10** | `TEXTURE` | `nil` | `nil` | Always `nil` in modern Auctioneer scans to save `SavedVariables` space. |
| **11** | `COUNT` | Integer | `1` | Stack size / quantity listed (`6` for a stack of 6). |
| **12** | `QUALITY` | Integer | `1` | Item rarity (`0` = Poor, `1` = Common, `2` = Uncommon, `3` = Rare, `4` = Epic, `5` = Legendary). |
| **13** | `CANUSE` | Boolean | `true` | `true` if usable by the scanning character; `false` otherwise. |
| **14** | `ULEVEL` | Integer | `0` | Required character level to use the item (`0` if none). |
| **15** | Unused | Integer | `0` | Kept in the tuple for positional compatibility. |
| **16** | `MININC` | Integer | `0` | Always `0` on the modern Retail-style AH API. |
| **17** | `BUYOUT` | Integer | `9449` | **Active listing price in copper** (e.g., `9449` = `94s 49c`; for commodities/stacks, check unit vs. stack pricing behavior). A value of `0` means the listing has no buyout. |
| **18** | `CURBID` | Integer | `0` | Always `0` on the modern Retail-style AH API. |
| **19** | `AMHIGH` | Boolean | `false` | Always `false` on the modern Retail-style AH API. |
| **20** | `SELLER` | String | `""` | Empty string `""` (the modern AH API does not expose seller names). |
| **21** | `FLAG` | Integer | `0` | Bitmask for internal Auctioneer scan/filter flags (`0` by default). |
| **22** | `ID` | String | `""` | Empty string `""` in modern Auctioneer (`Auc-ScanData` no longer assigns sequential integer IDs here). |
| **23** | `ITEMID` | Integer | `253667` | Base numeric WoW Item ID. |
| **24** | `SUFFIX` | Integer | `0` | Legacy random suffix ID; always `0` in Forever because random stats use `bonusID`s in `LINK` (`[1]`). |
| **25** | `FACTOR` | Integer | `0` | Legacy random suffix scaling factor; always `0`. |
| **26** | `ENCHANT` | Integer | `0` | Legacy permanent enchant ID column; `0` unless parsed from `LINK`. |
| **27** | `SEED` | Integer | `0` | Legacy unique item seed column; always `0`. |

