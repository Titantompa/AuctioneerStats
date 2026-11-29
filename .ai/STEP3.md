# Step 3: Statistical Arbitrage Analytics — UTC Materialized Cache, Quantity-Weighted P5 & Liquidity Depth

## Goal
Build the core statistical arbitrage analytics feature: a lazy-materialized, UTC-normalized hourly statistics cache in SQLite using **quantity-weighted 5th percentile (`P5UnitPrice`)** as the primary market-clearing price, an arbitrage item screener (`/`), and an item analytics view (`/item/{ItemId}`) that renders **intra-day unit-price fluctuations (Weekday vs. Weekend in the user's local timezone)** and **liquidity depth at different price levels**.

## Requirements

### 1. Materialized Cache Entity (`Data/ItemHourlyStatCache.cs` & `AppDbContext.cs`)
Add a persistent cache table in SQLite so expensive percentile/median aggregations are computed **on-demand when first requested** and reused until a newer scan is imported:
- **`ItemHourlyStatCache`**:
  - `Id` (`long`, PK)
  - `RealmId` (`int`, FK -> `Realm.Id`)
  - `FactionId` (`int`, FK -> `Faction.Id`)
  - `ItemId` (`int`)
  - `LookbackDays` (`int` — `7`, `30`, or `0` for All-Time)
  - `DayOfWeekUtc` (`int` — `0` = Sunday through `6` = Saturday, strictly UTC)
  - `HourUtc` (`int` — `0` through `23`, strictly UTC)
  - `SnapshotCount` (`int` — number of distinct scans observed in this UTC day/hour slot)
  - `MinUnitPrice` (`long` — copper)
  - `P5UnitPrice` (`long` — quantity-weighted 5th percentile unit price in copper; primary market clearing floor)
  - `P25UnitPrice` (`long` — 25th percentile unit price in copper)
  - `MedianUnitPrice` (`long` — 50th percentile unit price in copper)
  - `AvgListedUnits` (`double` — average total supply per scan in this slot)
  - `CacheVersionTimestamp` (`long` — equals `MAX(LastScannedTimestamp)` for `(RealmId, FactionId)` when materialized)
- **Indexes:**
  - Unique composite index on `(RealmId, FactionId, ItemId, LookbackDays, DayOfWeekUtc, HourUtc)`.
- Create and apply a new EF Core migration (`AddItemHourlyStatCache`).

### 2. Shared WoW Currency Component (`Components/Shared/WowMoney.razor`)
- Reusable component taking `long Copper` (supports positive and negative values) and rendering aligned (`tabular-nums`) Gold (`g`), Silver (`s`), and Copper (`c`) spans using Tailwind classes (`text-amber-400`, `text-slate-300`, `text-orange-400`).

### 3. Arbitrage Analytics Service (`Services/ArbitrageAnalyticsService.cs`)
Register as a scoped/transient service using `IDbContextFactory<AppDbContext>`. All price calculations must normalize to **unit price** (`BuyoutPrice / Quantity`) for entries where `BuyoutPrice > 0` and `Quantity > 0`:
- **Quantity-Weighted P5 Snapshot Calculation:**
  - Within each scan snapshot (`LastScannedTimestamp`), sort active listings ascending by `UnitPrice` and sum `Quantity` to obtain `totalUnits`.
  - If `totalUnits < 10`, set `P5UnitPrice = MinUnitPrice` (prevents low-stock distortion).
  - Otherwise, accumulate `Quantity` across the sorted listings until cumulative units reach `(long)Math.Ceiling(totalUnits * 0.05)`, and record that listing's `UnitPrice` as `P5UnitPrice` (similarly compute quantity-weighted `P25UnitPrice` and `MedianUnitPrice`).
- **Lazy UTC Materialization (`GetOrMaterializeUtcGridAsync`):**
  - Accepts `(int realmId, int factionId, int itemId, int lookbackDays)`.
  - Checks `MAX(LastScannedTimestamp)` in `AuctionEntries` for `(realmId, factionId)` (`currentDataVersion`).
  - Queries `ItemHourlyStatCache` for matching `(realmId, factionId, itemId, lookbackDays)`.
  - If rows exist and `CacheVersionTimestamp == currentDataVersion`, return them immediately without touching `AuctionEntries`.
  - Otherwise, query `AuctionEntries` in the lookback window, group by scan snapshot (`LastScannedTimestamp`), compute each snapshot's `MinUnitPrice`, `P5UnitPrice`, `P25UnitPrice`, `MedianUnitPrice`, and total units, aggregate across snapshots per `(DayOfWeekUtc, HourUtc)` slot (taking the median across snapshots in each slot, up to `7 × 24 = 168` slots), replace stale rows in `ItemHourlyStatCache` with `CacheVersionTimestamp = currentDataVersion`, and return the fresh UTC grid.
- **Timezone Projection Helper (`ProjectToLocalTimeZone`):**
  - Pure C# projection method taking the `168`-slot UTC grid and a `TimeZoneInfo`.
  - Shifts each `(DayOfWeekUtc, HourUtc)` into `(LocalDayOfWeek, LocalHour)` so **Weekdays (Mon–Fri)** vs. **Weekends (Sat–Sun)** and the `00:00–23:00` hourly buckets accurately reflect the requesting user's local clock without altering the UTC cache.
- **Item Screener (`SearchItemsAsync`):**
  - Filter by `RealmId`, `FactionId`, partial `ItemName`, and `ItemType` (quick filter for `"Trade Goods"`).
  - Return matching items with latest snapshot `MinUnitPrice`, latest `TotalUnitsAvailable`, and **Intra-Day Spread %** computed from cached/materialized hourly **`P5UnitPrice`** values (`(PeakHourlyP5 - TroughHourlyP5) / TroughHourlyP5 * 100`).
- **Liquidity at Price Levels (`GetLiquidityDepthAsync`):**
  - Inspect the **most recent snapshot** (`MAX(LastScannedTimestamp)`) for `(RealmId, FactionId, ItemId)`.
  - Group active listings by exact `UnitPrice` (or compact price brackets if >25 distinct price points exist), sorted ascending from lowest unit price to highest.
  - Return `UnitPrice`, `AuctionCount`, `UnitsAtLevel`, `CumulativeUnits`, `CumulativeCostCopper`, and `PercentOfTotalSupply`.

### 4. Dashboard Arbitrage Screener (`Components/Pages/Home.razor` at `/`)
Keep the 3 top KPI cards from Step 2, and render the interactive **Item Arbitrage Screener** (`@rendermode InteractiveServer`) when data exists:
- Realm / Faction selector dropdown (auto-selected if only one exists).
- Search input + quick category filter chips (`All`, `Trade Goods`, `Consumable`, `Gem`).
- High-density Tailwind table (`tabular-nums`) sorted by **Intra-Day Spread %** or **Available Supply**:
  - Item Name & SubType, Current Min Unit Price (`<WowMoney>`), Current Supply, Intra-Day P5 Low vs. High (`<WowMoney>`), and Spread % badge (green when `>= 15%`).
  - Clicking any row navigates to `/item/{ItemId}`.

### 5. Item Arbitrage Detail Page (`Components/Pages/ItemAnalytics.razor` at `/item/{ItemId:int}`)
Use `@rendermode InteractiveServer` with zero-dependency inline `<svg>` charts:
- **Browser Timezone Detection:** On `OnAfterRenderAsync(firstRender)`, detect the user's IANA timezone via a tiny JS interop call (`Intl.DateTimeFormat().resolvedOptions().timeZone`) and resolve `TimeZoneInfo.FindSystemTimeZoneById(...)` (falling back to UTC if unavailable) so hourly curves and Weekday/Weekend splits match the user's local day/time. Display the active timezone badge in the header.
- **Controls:** Lookback selector (`7d`, `30d`, `All`) and Day Split toggle (`Compare Weekday vs. Weekend`, `All Days`, `Weekdays Only`, `Weekends Only`).
- **Panel 1: Intra-Day Clearing Price Fluctuation (00:00–23:00 Local Time):**
  - Responsive inline `<svg>` line/area chart plotting hourly **`P5UnitPrice`** (Weekday curve in cyan/sky, Weekend curve in warm amber `amber-400`, interactive hover tooltip showing `P5UnitPrice`, `MinUnitPrice`, and `MedianUnitPrice` formatted via `<WowMoney>` plus sample count).
  - Callout cards for **Best Local Buy Hour** and **Best Local Sell Hour** based on **`P5UnitPrice`**, with estimated net profit after the **5% AH cut**.
- **Panel 2: Liquidity at Price Levels (Latest Scan Order Book):**
  - Horizontal depth bar visualization + table sorted from lowest unit price upward showing `UnitPrice`, `Stacks / Units`, `Cumulative Units & Supply %`, and `Cumulative Buyout Cost` (`<WowMoney>`).

## Out of Scope (Do NOT Implement Yet)
- **No Background Pre-Warming Jobs:** Cache entries must only be calculated lazily on-demand when requested by a user.
- **No Trade Ledger / Inventory Tracking:** Do not track personal purchases or realized profit logs yet.
- **No External Charting JS Libraries:** Render charts using clean Blazor inline `<svg>` elements.

## Output Instructions
- Provide the `dotnet ef migrations add AddItemHourlyStatCache` CLI command.
- Provide complete code for `Data/ItemHourlyStatCache.cs`, updated `Data/AppDbContext.cs`, `Components/Shared/WowMoney.razor`, `Services/ArbitrageAnalyticsService.cs`, `Components/Pages/Home.razor`, and `Components/Pages/ItemAnalytics.razor`.
- Update `Program.cs` to register `ArbitrageAnalyticsService`.
- Output the updated `STATE.md` at the end.

