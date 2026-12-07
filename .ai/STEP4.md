# Step 4: WoW Item Icons, Lazy Local Disk Cache & `<WowItemBadge>` UI

## Goal
Extract item icon texture names and item quality from `Auc-ScanData.lua`, store them in a normalized `ItemCatalog` table, serve icons through a lazy local disk cache (`/icons/{iconName}.jpg` stored in `{DataDirectory}/icons/`), and render authentic WoW item icons with quality-colored borders across the UI.

## Requirements

### 1. Item Metadata Table (`Data/ItemCatalog.cs` & `AppDbContext.cs`)
Create a normalized lookup table keyed by `ItemId`:
- **`ItemCatalog`**:
  - `ItemId` (`int`, PK, `ValueGeneratedNever` — matches WoW `item:<id>`)
  - `Name` (`string`, required)
  - `ItemType` (`string`, required)
  - `ItemSubType` (`string`, required)
  - `ItemLevel` (`int`)
  - `Quality` (`int` — `0`=Poor, `1`=Common, `2`=Uncommon, `3`=Rare, `4`=Epic, `5`=Legendary)
  - `IconName` (`string?` — normalized lowercase icon slug without path or extension, e.g., `"inv_fabric_netherweave"`)
- Create and apply an EF Core migration (`AddItemCatalog`).

### 2. Update Parser & Import Pipeline (`AuctioneerParser.cs` & `ScanImportService.cs`)
- In `AuctioneerParser.cs`, extract two additional fields from each `ropes` tuple:
  - **Index 10 (`Texture`):** Extract the filename after the last `\` or `/`, strip any file extension, and convert to lowercase (e.g., `"Interface\\Icons\\INV_Misc_Herb_07"` -> `"inv_misc_herb_07"`).
  - **Index 12 (`Quality`):** Parse as `int` (default to `1` if `nil` or missing).
- In `ScanImportService.cs`, during scan import, upsert distinct items from the parsed batch into `ItemCatalogs` (inserting new `ItemId`s and updating `IconName`/`Quality` if previously null).

### 3. Verified Lazy Local Disk Icon Cache (`Services/IconCacheService.cs` & Minimal API Endpoint)
Store cached `.jpg` icons in `{Storage:DataDirectory}/icons/` (create the directory on startup in `Program.cs` alongside `{DataDirectory}/keys`):
- **Bundle a default fallback image** at `wwwroot/images/inv_misc_questionmark.jpg` (or generate a clean fallback image if missing) so missing icons never return broken images.
- **`IconCacheService` (Singleton, injecting `IDbContextFactory<AppDbContext>` and `IHttpClientFactory`):**
  - Register a named `HttpClient` (`"WowIconClient"`) with a 10-second timeout.
  - Maintain a thread-safe in-memory allowlist (`ConcurrentDictionary<string, byte>`) of valid `IconName` slugs present in `ItemCatalogs` (always pre-populated with `"inv_misc_questionmark"`).
  - Lazily populate this allowlist from `ItemCatalogs` on first check, and expose `RegisterAllowedIcons(IEnumerable<string> iconNames)` so `ScanImportService` updates the allowlist whenever new items are imported.
  - Validate `iconName` with a strict compiled regex (`^[a-z0-9_-]{1,64}$`) to prevent path traversal; if invalid, return `null` (endpoint responds `400 Bad Request`).
  - **Database Verification:** Check the allowlist; if `iconName` does not exist in `ItemCatalogs`, reject the request without touching disk or making any outbound HTTP request (endpoint responds `404 Not Found`).
  - Check if `{DataDirectory}/icons/{iconName}.jpg` already exists on disk; if so, return its file path immediately.
  - Use a per-icon `SemaphoreSlim` (`ConcurrentDictionary<string, SemaphoreSlim>`) to coalesce concurrent requests for the same uncached icon.
  - On cache miss for a verified icon, fetch `https://zamimg.com{iconName}.jpg`, write atomically (write to `.tmp` then `File.Move`), and return the cached path. If upstream returns non-success or times out, fall back to `wwwroot/images/inv_misc_questionmark.jpg`.
- **Minimal API Endpoint in `Program.cs` (`GET /icons/{iconName}.jpg`):**
  - Return `TypedResults.BadRequest()` if the slug format is invalid, `TypedResults.NotFound()` if the icon is not associated with any item in `ItemCatalogs`, or `TypedResults.PhysicalFile(path, "image/jpeg")` with `Cache-Control: public, max-age=2592000, immutable` (30-day browser cache).

### 4. Reusable Item Presentation Component (`Components/Shared/WowItemBadge.razor`)
Create a reusable Blazor component accepting `int ItemId`, `string ItemName`, `string? IconName`, `int Quality = 1`, `string Size = "md"` (`"sm"` = 24px, `"md"` = 32px, `"lg"` = 44px), and `bool LinkToAnalytics = true`:
- **Image Source:** Point `<img>` to `/icons/{SafeIconName}.jpg` (defaulting to `inv_misc_questionmark` if `IconName` is null/empty).
- **WoW Quality Styling (Vanilla CSS):**
  - Rounded border around the icon (`p-0.5 border rounded-md bg-canvas shrink-0`) and item title text color matching WoW item quality:
    - `0` (Poor): `border-zinc-600 text-zinc-400`
    - `1` (Common): `border-slate-500 text-slate-100`
    - `2` (Uncommon): `border-emerald-500 text-emerald-400`
    - `3` (Rare): `border-sky-500 text-sky-400`
    - `4` (Epic): `border-purple-500 text-purple-400`
    - `5` (Legendary): `border-amber-500 text-amber-400`
- When `LinkToAnalytics` is true, render as an interactive link to `/item/{ItemId}` with subtle hover styling.

### 5. Integrate `<WowItemBadge>` Across the UI
Update `ItemLookupService` to enrich its results from `ItemCatalogs` by `ItemId`, including `IconName`, `Quality`, and `ItemLevel`. Use fallback metadata for items without a catalog entry. Render `<WowItemBadge>` in these components.

1. **`Components/Pages/Home.razor` (Arbitrage Screener table):** Replace plain text item names in each row with `<WowItemBadge Size="sm" />` paired with the `ItemType / ItemSubType` subtitle.
2. **`Components/Pages/ItemAnalytics.razor` (Detail Page Header):** Display `<WowItemBadge Size="lg" LinkToAnalytics="false" />` prominently in the page header alongside `ItemLevel` and `ItemId`.

## Out of Scope (Do NOT Implement Yet)
- **No Wowhead Hover Tooltip Scripts:** Do not inject external `power.js` scripts.
- **No Bulk Pre-Download Background Jobs:** Icons must be fetched strictly on-demand when first rendered in the browser.

## Output Instructions
- Provide the `dotnet ef migrations add AddItemCatalog` CLI command.
- Provide complete code for `Data/ItemCatalog.cs`, `Services/IconCacheService.cs`, `Components/Shared/WowItemBadge.razor`, and updated sections of `Program.cs`, `AppDbContext.cs`, `AuctioneerParser.cs`, `ScanImportService.cs`, `ItemLookupService.cs`, `Home.razor`, and `ItemAnalytics.razor`.
- Output the updated `STATE.md` at the end.

