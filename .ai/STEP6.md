# Step 6: Explorable Item Category Tree (`/browse`)

## Goal
Build a collapsible WoW Auction House-style category browser (`/browse`) organized by catalog class, subclass, and item so users can discover arbitrage opportunities and crafting materials without remembering exact item names.

## Requirements

### 1. Category Discovery and Item Analytics

Extend `IItemLookupService` and `ItemLookupService` for the category tree. Group regional `BattleNetItem` rows by `ClassId` and then by `SubclassId` within each class. Pass both IDs when filtering by subclass. Use [Step 4 display labels](STEP4.md#item-metadata) for presentation and sorting.

- **`GetCategoryTreeAsync(string region, int houseId, bool onlyActiveSupply)`:**
  - Use [Step 3.4 lookup](STEP3-4.md#item-lookup) to get distinct observed items for the selected `(Region, HouseId)`. [Step 4 item eligibility](STEP4.md#item-visibility-and-reference-data)
  - Groups items into a hierarchical DTO (`CategoryNodeDto` -> `SubCategoryNodeDto`):
    - Parent: catalog class label (sorted alphabetically, with total distinct item count and active listing count).
    - Child: catalog subclass label within its parent class (sorted alphabetically, with distinct item count).
- Use the item lookup service for matching item IDs and display metadata, including quality from `BattleNetItem`. Fetch `MinUnitPrice`, `TotalUnitsAvailable`, and **Intra-Day Spread %** from `IArbitrageAnalyticsService` in one batch using the region, house ID, and matching item IDs. Apply **In Stock Only** to the resulting table rows.

### 2. Category Browser Page (`Components/Pages/BrowseCategories.razor` at `/browse`)
Use `@rendermode InteractiveServer` with a responsive two-column layout using vanilla CSS utility classes:
- **Top Filter Bar:**
  - **Auction House** selector dropdown.
  - Toggle checkbox/pill: **In Stock Only** (default `true` — filters to items with `TotalUnitsAvailable > 0` in the latest scan).
  - Quick inline filter input to narrow down items within the currently selected category node.
- **Left Column — Collapsible Category Tree:**
  - Renders class accordion/tree nodes using card styling.
  - Clicking a class expands or collapses its subclass children and selects the whole class.
  - Clicking a subclass filters the right-hand table to that subclass within its parent class, highlighting the active node in warm amber.
  - Displays subtle item count pills next to each category and sub-category.
- **Right Column — Category Item Table:**
  - Breadcrumb header showing `All Categories > {SelectedClass} > {SelectedSubclass}` and total matching items.
  - Sortable, high-density table (`tabular-nums`) displaying:
    - Item (`<WowItemBadge Size="sm" />`)
    - Item Level (`iLvl`)
    - Current Min Unit Price (`<WowMoney>`)
    - Available Supply (units)
    - Intra-Day Spread % badge (highlighted green when `>= 15%`)
  - Clicking any row navigates to `/item/{ItemId}` with the selected region and house ID.

### 3. Top Navigation Update (`Components/Layout/MainLayout.razor`)
- Add **Browse** (`/browse`) to the top navigation bar alongside **Dashboard** (`/`), **Crafting** (`/crafting`), and **Upload Scan** (`/upload`).

## Out of Scope (Do NOT Implement Yet)
- **No Schema Migrations:** Derive the hierarchy from the existing `BattleNetItem` class and subclass IDs.
- **No Drag-and-Drop or Custom Folder Tagging:** Keep the tree strictly driven by WoW's native item type/subtype metadata.

## Output Instructions
- Provide complete code for `Components/Pages/BrowseCategories.razor` and updated sections of `Services/ItemLookupService.cs` and `Components/Layout/MainLayout.razor`.
- Output the updated `STATE.md` at the end.

