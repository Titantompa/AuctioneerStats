# Step 6: Explorable Item Category Tree (`/browse`)

## Goal
Build a collapsible WoW Auction House-style category browser (`/browse`) organized by `ItemType` -> `ItemSubType` -> Items so users can discover arbitrage opportunities and crafting materials without remembering exact item names.

## Requirements

### 1. Category Tree Query Methods (`Services/ArbitrageAnalyticsService.cs`)
Extend `ArbitrageAnalyticsService` (reusing `IDbContextFactory<AppDbContext>` and `ItemHourlyStatCache`) with two focused query methods—no database schema changes required:
- **`GetCategoryTreeAsync(int realmId, int factionId, bool onlyActiveSupply)`:**
  - Queries `ItemCatalogs` joined with latest snapshot supply metrics for `(realmId, factionId)`.
  - Groups items into a hierarchical DTO (`CategoryNodeDto` -> `SubCategoryNodeDto`):
    - Parent: `ItemType` (sorted alphabetically, with total distinct item count and active listing count).
    - Child: `ItemSubType` (sorted alphabetically, with distinct item count).
- **`GetItemsByCategoryAsync(int realmId, int factionId, string itemType, string? itemSubType, bool onlyActiveSupply)`:**
  - Returns all matching items enriched with `IconName` and `Quality` from `ItemCatalogs`, latest snapshot `MinUnitPrice`, `TotalUnitsAvailable`, and **Intra-Day Spread %** (from `ItemHourlyStatCache` / `ArbitrageAnalyticsService`).

### 2. Category Browser Page (`Components/Pages/BrowseCategories.razor` at `/browse`)
Use `@rendermode InteractiveServer` with a responsive two-column layout matching the Tailwind dark-mode theme:
- **Top Filter Bar:**
  - **Realm / Faction** selector dropdown.
  - Toggle checkbox/pill: **In Stock Only** (default `true` — filters to items with `TotalUnitsAvailable > 0` in the latest scan).
  - Quick inline filter input to narrow down items within the currently selected category node.
- **Left Column — Collapsible Category Tree (`w-full lg:w-72 shrink-0`):**
  - Renders `ItemType` accordion/tree nodes (`bg-slate-900 border border-slate-800 rounded-xl p-3`).
  - Clicking an `ItemType` expands/collapses its `ItemSubType` children and selects the whole `ItemType`.
  - Clicking an `ItemSubType` filters the right-hand table strictly to that sub-category, highlighting the active node in warm amber (`bg-amber-500/10 text-amber-400 border-l-2 border-amber-400`).
  - Displays subtle item count pills next to each category and sub-category.
- **Right Column — Category Item Table (`flex-1`):**
  - Breadcrumb header showing `All Categories > {SelectedItemType} > {SelectedItemSubType}` and total matching items.
  - Sortable, high-density Tailwind table (`tabular-nums`) displaying:
    - Item (`<WowItemBadge Size="sm" />`)
    - Item Level (`iLvl`)
    - Current Min Unit Price (`<WowMoney>`)
    - Available Supply (units)
    - Intra-Day Spread % badge (highlighted green when `>= 15%`)
  - Clicking any row navigates directly to `/item/{ItemId}`.

### 3. Top Navigation Update (`Components/Layout/MainLayout.razor`)
- Add **Browse** (`/browse`) to the top navigation bar alongside **Dashboard** (`/`), **Crafting** (`/crafting`), and **Upload Scan** (`/upload`).

## Out of Scope (Do NOT Implement Yet)
- **No Schema Migrations:** Do not add new tables or columns; derive the hierarchy directly from `ItemCatalogs.ItemType` and `ItemCatalogs.ItemSubType`.
- **No Drag-and-Drop or Custom Folder Tagging:** Keep the tree strictly driven by WoW's native item type/subtype metadata.

## Output Instructions
- Provide complete code for `Components/Pages/BrowseCategories.razor` and updated sections of `Services/ArbitrageAnalyticsService.cs` and `Components/Layout/MainLayout.razor`.
- Output the updated `STATE.md` at the end.

