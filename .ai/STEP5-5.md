# Step 5.5 — Recipe Links on Item Pages

## Goal

Let users follow an item to recipes that yield it or consume it, then continue through the recipe's ingredient and output links in the same auction house. [Step 5 shared conventions](STEP5.md#shared-conventions)

## Deliverables

### Recipe Eligibility

- Match the item page's exact item ID against retained recipe definitions in the selected region's `static-forever-{region}` catalog with locale `en_GB`. Reuse the recipe detail's completeness checks for item metadata and quantities. A retained definition can qualify regardless of its profession or skill-tier memberships. [Recipe definitions](STEP5-1.md#profession-and-recipe-discovery) · [Recipe detail](STEP5-3.md#recipe-detail-page)
- Require a complete per-craft estimate in the selected auction house. Use the Crafting explorer's seven-day median of hourly P5, vendor purchase fallback for ingredients, and the higher of auction proceeds after the 5% cut and vendor sell-back for outputs. Use the existing fixed quantities or range midpoints. A complete estimate covers every ingredient and every output in the applicable alternative. Include auction, vendor, and mixed estimates, including gains, losses, and break-even. Use the same seven-day basis regardless of the item chart's lookback and day mode. [Crafting explorer pricing](STEP5-3.md#crafting-explorer) · [Per-craft estimates](STEP5-2.md#per-craft-estimate)
- For **Produced by**, require the item in a complete priced output alternative. When faction-specific outputs exist, they replace generic outputs. For **Used in**, require the item as an ingredient and at least one complete priced output alternative. Evaluate Alliance and Horde alternatives independently. A completed estimate for one faction qualifies only that faction's outputs.
- Find matching candidates by item ID before requesting prices. Batch the existing item analytics and vendor price reads for distinct input and applicable output IDs across the candidates. Reuse the explorer's pricing rules and cache behavior. Keep the lookup scoped to the current item and resolved market.

### Item Page

- On `/item/{ItemId:int}`, place **Produced by** and **Used in** directly below the market summary and house choices, above the intraday chart and liquidity depth. Show both lists after the item page resolves a selected auction house. When several houses match and the market is unresolved, use the existing house chooser to resolve it. [Item visibility](STEP4.md#item-visibility-and-reference-data)
- Show one linked recipe name per recipe ID in each list. If the item is both an ingredient and an applicable output, the recipe can appear in both. Show the applicable **Alliance** and **Horde** labels once per entry. In **Produced by**, label the priced alternatives that yield the item. In **Used in**, label the priced alternatives that use the shared ingredients. Sort each list by case-insensitive recipe name, then recipe ID.
- Use keyboard-accessible links to `/recipe/{RecipeId:int}` with `region` and `houseId` from the resolved market, including when a direct item URL resolves a single house without those query parameters. The recipe detail's existing ingredient and output links use the same market when the destination item page is available. [Recipe detail navigation](STEP5-3.md#recipe-detail-page)
- Give each list a role-specific empty message. Show a loading status and offer a retry if the recipe lookup fails. Keep the market summary and item analytics available while recipe links load or retry. Cancel pending lookups on item or market changes and disposal, and discard superseded results.

## Acceptance Checks

- With the authenticated integration host and migrated SQLite, verify exact item ID matching, catalog scope by region and locale, and complete recipe validation. Cover duplicate ingredient or output rows, multiple tier memberships, an item that is both produced and used, and recipes with identical names. Check that results appear once per list and that names sort case-insensitively with recipe ID as the tie-breaker.
- Verify eligibility with auction-only, vendor-only, and mixed prices. Include a complete estimate with a loss and a recipe missing a price on each side in turn. Put a required auction price in a different house and verify that it cannot qualify the recipe. Give Alliance and Horde different outputs, price only one alternative, and verify that **Produced by** lists the priced output and **Used in** labels only the priced alternative. Verify that a generic output is superseded when faction-specific outputs are present.
- Verify market-scoped recipe links for an explicit house and for a direct item URL that resolves one house. For an ambiguous item URL, select a house before checking the lists. Follow a recipe link and then an available ingredient or output link back to its item page. Verify that both hops keep the same region and house ID.
- In a browser, verify the placement, empty messages, keyboard navigation, loading and retry states, and that changing the item or house during a pending load cannot show stale links. Change the chart lookback and day mode and verify that the recipe lists retain their seven-day pricing basis. [Integration test conventions](CONTEXT.md#integration-tests)

## Implementation Handoff

- Complete [Step 5.4](STEP5-4.md) before implementing this milestone.
- Update [STATE.md](STATE.md) after implementing and verifying Step 5.5.
