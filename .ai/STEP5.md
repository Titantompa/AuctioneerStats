# Step 5: Item Dependencies & Intra-Day Crafting Arbitrage

## Goal
Build a crafting and material dependency analyzer (`/crafting`) that compares the intra-day market-clearing price curves (**quantity-weighted `P5UnitPrice`**) of input materials against crafted/converted output items (e.g., `Copper Ore` -> `Copper Bar` or multi-reagent recipes), calculating net profit after the 5% AH cut across all 24 hours of the user's local day.

## Requirements

### 1. Crafting Recipe Entities (`Data/CraftingRecipe.cs`, `Data/CraftingRecipeIngredient.cs` & `AppDbContext.cs`)
Allow users to save recurring material-to-product relationships in SQLite:
- **`CraftingRecipe`**:
  - `Id` (`int`, PK)
  - `Name` (`string`, required — e.g., `"Smelt Copper Bar"`, `"Bolt of Netherweave"`)
  - `OutputItemId` (`int` — WoW ItemId of the resulting item)
  - `OutputQuantity` (`int` — how many units are produced per craft, default `1`)
  - `VendorCostCopper` (`long` — optional fixed vendor reagent cost per craft, e.g., vials/thread, default `0`)
  - `CreatedAtUtc` (`DateTime` UTC)
  - `Ingredients` (`List<CraftingRecipeIngredient>`)
- **`CraftingRecipeIngredient`**:
  - `Id` (`int`, PK)
  - `CraftingRecipeId` (`int`, FK -> `CraftingRecipe.Id`, cascade delete)
  - `InputItemId` (`int` — WoW ItemId of the required material)
  - `Quantity` (`int` — units required per craft, default `1`)
- Create and apply an EF Core migration (`AddCraftingRecipes`).

### 2. Crafting Arbitrage Service (`Services/CraftingArbitrageService.cs`)
Register as a scoped or transient service. Inject `IArbitrageAnalyticsService` for UTC profiles backed by `ItemHourlyStatCache` and `IDbContextFactory<AppDbContext>` for recipe data.
- **Recipe CRUD (`GetRecipesAsync`, `SaveRecipeAsync`, `DeleteRecipeAsync`):**
  - Keep recipe inputs and outputs as item IDs. Resolve their names and quality from regional `BattleNetItem` rows through `IItemLookupService` for the selected `(Region, HouseId)`. Apply [Step 4 item eligibility](STEP4.md#item-visibility-and-reference-data) to items displayed or selected for analysis. Metadata expiry must preserve saved recipes.
- **Intra-Day Dependency Analysis (`AnalyzeDependencyAsync`):**
  - Accepts `Region`, `HouseId`, `OutputItemId`, `OutputQuantity`, `VendorCostCopper`, a list of `(InputItemId, Quantity)`, and `LookbackDays` (`7`, `30`, `0`).
  - Fetches the UTC profiles for the output item and every input ingredient using `IArbitrageAnalyticsService`. The Blazor page projects the profiles into the user's **All Days**, **Weekdays**, or **Weekends** view before passing the aligned price values to the calculation.
  - For each aligned set of price values, computes based on quantity-weighted **`P5UnitPrice`** (the realistic market-clearing buy/undercut price):
    - `TotalInputCostCopper`: $\sum (\text{InputP5UnitPrice}_h \times \text{IngredientQuantity}) + \text{VendorCostCopper}$
    - `GrossOutputRevenueCopper`: $\text{OutputP5UnitPrice}_h \times \text{OutputQuantity}$
    - `NetOutputRevenueCopper` is `GrossOutputRevenueCopper × 0.95`, rounded away from zero to whole copper after the 5% auction-house cut.
    - `SameHourNetProfitCopper` is `(GrossOutputRevenueCopper × 0.95) − TotalInputCostCopper`, rounded away from zero after subtraction. Use the same rule for the cross-hour profit estimate. [Copper amounts](CONTEXT.md#copper-amounts)
    - `MarginPercent`: profit divided by `TotalInputCostCopper` (`%`).
    - `BottleneckLiquidityUnits`: minimum available units in the latest snapshot across all required inputs (converted to max craftable output units) vs. current output supply.
  - Also computes **Optimal Cross-Hour Strategy**: identifies the cheapest input price and highest output price using `P5UnitPrice`, along with the resulting cross-hour net profit after the 5% AH cut. The page displays the local hours corresponding to those price points.

### 3. Navigation & Crafting Arbitrage Page (`Components/Pages/Crafting.razor` at `/crafting`)
- Add a **Crafting / Dependencies** link to the top navigation bar in `Components/Layout/MainLayout.razor`.
- Build `Crafting.razor` (`@rendermode InteractiveServer`) with:
  - **Auction House**, **Lookback (`7d` / `30d` / `All`)**, **Day Split (`All Days` / `Weekdays` / `Weekends`)**, and browser **Timezone** detection (matching `ItemAnalytics.razor`).
  - **Two Ways to Select Dependencies:**
    1. **Quick Ad-Hoc Comparison Bar:** Pick an Input Item and Output Item using the item lookup service for the selected region and auction house. Enter the input and output quantities and optional vendor cost to analyze immediately without saving.
    2. **Saved Recipes Sidebar / Bar:** Load, save, or delete reusable recipes (displaying `<WowItemBadge Size="sm" />` for ingredients and output).
  - **Summary Callout Cards:**
    - **Best Hour to Buy Inputs** (`<WowMoney>` P5 material cost + local hour)
    - **Best Hour to Sell Output** (`<WowMoney>` net P5 revenue after 5% cut + local hour)
    - **Peak Cross-Hour Profit & Margin %** (`<WowMoney>` per craft)
    - **Current Craftable Liquidity** (how many crafts current AH material supply supports)
  - **Dual-Series Intra-Day SVG Chart (00:00–23:00 Local Time):**
    - Plots **Total Material Input Cost (P5)** (cyan/sky line) vs. **Net Output Revenue after 5% AH Cut (P5)** (amber/gold line) across all 24 hours, shading profitable hours in subtle emerald green and showing exact `<WowMoney>` profit/loss on hover.
  - **24-Hour Breakdown Table (`tabular-nums`):**
    - Hour (`00:00`–`23:00`), Material Cost (`<WowMoney>`), Output Price (`<WowMoney>`), Net After 5% Cut (`<WowMoney>`), Same-Hour Profit (`<WowMoney>`), and Margin %.

## Out of Scope (Do NOT Implement Yet)
- **No Auto-Importing WoW Recipe Databases:** Users create/compare recipes manually or via quick-compare.
- **No Trade Execution / Accounting Ledger:** Do not track personal craft queues or inventory yet.

## Output Instructions
- Provide the `dotnet ef migrations add AddCraftingRecipes` CLI command.
- Provide complete code for `Data/CraftingRecipe.cs`, `Data/CraftingRecipeIngredient.cs`, `Services/CraftingArbitrageService.cs`, `Components/Pages/Crafting.razor`, and updates to `Data/AppDbContext.cs`, `Program.cs`, and `Components/Layout/MainLayout.razor`.
- Output the updated `STATE.md` at the end.

