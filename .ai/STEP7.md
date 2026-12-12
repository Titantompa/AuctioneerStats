# Step 7: Item Watchlist (Favorites) & Outlier-Resistant Next Buy/Sell Window Alerts

## Goal
Allow users to flag items as favorites, manage them on a dedicated `/favorites` page, and view a live **Favorites Quick-Watchlist** section at the bottom of the main dashboard (`/`) showing current unit prices and the **next upcoming optimal buy and sell windows** in the user's local timezone—using outlier-stripped, volatility-scaled peak/trough detection on the quantity-weighted **`P5UnitPrice`** curve.

## Requirements

### 1. Database Entity (`Data/FavoriteItem.cs` & `AppDbContext.cs`)
Create a clean watchlist table in SQLite:
- **`FavoriteItem`**:
  - `Id` (`int`, PK)
  - `Region` (`string`) and `HouseId` (`int`) identify the auction house.
  - `ItemId` (`int`)
  - `Notes` (`string?` — optional short user note, e.g., `"Buy under 15g"`, max 200 chars)
  - `CreatedAtUtc` (`DateTime` UTC)
- **Indexes:**
  - Unique composite index on `(Region, HouseId, ItemId)` so an item cannot be favorited twice for the same auction house.
- Create and apply an EF Core migration (`AddFavoriteItems`).

### 2. Watchlist & Outlier-Resistant Peak/Trough Service (`Services/FavoritesService.cs`)
Register as a scoped/transient service using `IDbContextFactory<AppDbContext>` and `ArbitrageAnalyticsService`:
- **Favorite Management:**
  - `IsFavoriteAsync(string region, int houseId, int itemId)`
  - `ToggleFavoriteAsync(string region, int houseId, int itemId)` (adds if missing, removes if present, returns new `bool` state)
  - `UpdateNoteAsync(int favoriteId, string? notes)`
  - `RemoveFavoriteAsync(int favoriteId)`
- **Outlier-Resistant, Volatility-Aware Peak & Trough Detection (`GetFavoritesWithTimingAsync`):**
  - Accepts `string region, int houseId` and `int lookbackDays = 30`.
  - Load favorites for the selected `(Region, HouseId)` that meet [Step 4 item eligibility](STEP4.md#item-visibility-and-reference-data). Use `IItemLookupService` for the regional `BattleNetItem` name, class ID, subclass ID, and quality. Fetch the latest `MinUnitPrice` and `TotalUnitsAvailable` for the same house. Preserve favorites and notes when metadata expires.
  - Loads the UTC **`P5UnitPrice`** grid through `ArbitrageAnalyticsService`. The Blazor presentation layer projects the grid to the user's timezone, selects the current weekday or weekend profile, and passes its price and sample-count values to the peak/trough calculation.
  - **Step A — Cross-Hour Outlier Stripping (Modified Z-Score / MAD):**
    - Across all populated hours in the 24-hour **`P5UnitPrice`** curve, compute the daily median clearing price ($\tilde{P}$) and **Median Absolute Deviation** ($\text{MAD} = \text{median}(|P_{5,h} - \tilde{P}|)$).
    - Winsorize (clamp) isolated single-hour outliers where $|P_{5,h} - \tilde{P}| > 3.5 \times \text{MAD}$ (especially when `SnapshotCount < 3`) to $\tilde{P} \pm 3.5 \times \text{MAD}$ so fluke scans do not create false peaks or troughs.
  - **Step B — Volatility-Scaled Prominence Threshold:**
    - Compute a dynamic prominence threshold scaled to the item's hourly volatility:
      `prominenceThreshold = Math.Max(0.05 * dailyMedian, 0.75 * mad)`
    - Smooth minor 1-hour jitter using a 3-hour circular weighted moving average (`0.25 * prev + 0.50 * curr + 0.25 * next`) when detecting curve direction, while keeping actual `P5UnitPrice` for display.
    - **Buy Troughs:** Hours that are local minima on the smoothed circular 24h curve AND satisfy `hourP5Price <= dailyMedian - prominenceThreshold`.
    - **Sell Peaks:** Hours that are local maxima on the smoothed circular 24h curve AND satisfy `hourP5Price >= dailyMedian + prominenceThreshold`.
    - **Low-Volatility Fallback:** If no hours clear `prominenceThreshold`, select the global minimum `P5UnitPrice` hour as the single buy window and global maximum `P5UnitPrice` hour as the single sell window (marking `IsLowVolatility = true`).
  - **Step C — Next Upcoming Window Selection in Blazor:**
    - In the presentation layer, compare the projected troughs/peaks against the user's current local time (`TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, userTimeZone)`):
      - Set **`NextBuyWindow`**: the current hour if inside a buy trough (`IsBuyWindowNow = true`), otherwise the soonest upcoming local buy trough hour (wrapping to the next day if needed), with expected `<WowMoney>` `P5UnitPrice` and countdown (`"Now"` or `"in Xh"`).
      - Set **`NextSellWindow`**: the current hour if inside a sell peak (`IsSellWindowNow = true`), otherwise the soonest upcoming local sell peak hour, with expected `<WowMoney>` `P5UnitPrice` and net profit estimate after the **5% AH cut**.

### 3. Favorite Star Toggle Button (`Components/Shared/FavoriteToggleButton.razor`)
- Reusable interactive star icon button (`★` amber when favorited, `☆` muted slate when not) accepting `Region`, `HouseId`, and `ItemId`.
- Integrate `<FavoriteToggleButton>` into:
  1. **`Components/Pages/ItemAnalytics.razor`:** Prominently in the item header next to `<WowItemBadge>`.
  2. **`Components/Pages/Home.razor` & `Components/Pages/BrowseCategories.razor`:** As a compact action column in the item tables so users can star/unstar items directly while browsing.

### 4. Dedicated Favorites Management Page (`Components/Pages/Favorites.razor` at `/favorites`)
- Add **Favorites** (`/favorites`) to the top navbar in `Components/Layout/MainLayout.razor`.
- Use `@rendermode InteractiveServer` with browser timezone detection:
  - Auction house selector and Lookback selector (`7d`, `30d`, `All`).
  - Full management table/cards showing `<WowItemBadge>`, Current Min Price (`<WowMoney>`), Current Supply, **Next Buy Window** (hour + expected P5 price + `"BUY NOW"` badge if active), **Next Sell Window** (hour + expected P5 price + `"SELL NOW"` badge if active), inline editable **Notes** field, and a **Remove** button.

### 5. Dashboard Quick-Watchlist Section (`Components/Pages/Home.razor` at `/`)
- At the bottom of `Home.razor` (below the Arbitrage Screener), render a **Favorited Items — Quick Watchlist** card (`bg-slate-900 border border-slate-800 rounded-xl p-5`) when the user has at least one favorited item for the selected auction house (with a `"Manage Favorites ->"` link to `/favorites`):
  - Compact high-density table (`tabular-nums`) displaying:
    - Item (`<WowItemBadge Size="sm" />`)
    - Current Min Price (`<WowMoney>`) & Current Price vs. Next Buy Target indicator
    - **Next Buy Window** (Local HH:00 + expected `<WowMoney>` P5 price + `"Now"` / `"in Xh"` badge)
    - **Next Sell Window** (Local HH:00 + expected `<WowMoney>` P5 price + `"Now"` / `"in Xh"` badge)
    - Estimated Net Spread (`<WowMoney>` after 5% AH cut)

## Out of Scope (Do NOT Implement Yet)
- **No Push/Email/Discord Notifications:** Keep buy/sell timing strictly visible inside the web UI.
- **No Automated Price Threshold Rules Engine:** Keep user notes free-text rather than building a complex alert rule builder.

## Output Instructions
- Provide the `dotnet ef migrations add AddFavoriteItems` CLI command.
- Provide complete code for `Data/FavoriteItem.cs`, `Services/FavoritesService.cs`, `Components/Shared/FavoriteToggleButton.razor`, `Components/Pages/Favorites.razor`, and updated sections of `Data/AppDbContext.cs`, `Program.cs`, `Components/Layout/MainLayout.razor`, `Components/Pages/Home.razor`, `Components/Pages/ItemAnalytics.razor`, and `Components/Pages/BrowseCategories.razor`.
- Output the updated `STATE.md` at the end.

