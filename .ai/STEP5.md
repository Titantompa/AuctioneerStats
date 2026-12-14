# Step 5 — Crafting and Commodity Analysis

## Goal

Import the Battle.net recipe catalog for WoW: Forever, explore what recipes consume and produce, and use existing commodity statistics to estimate crafting costs and returns.

## Milestones

Complete the milestones in order. Review each milestone's open decisions before implementing it.

| Milestone | Deliverable |
| --- | --- |
| [5.1 Battle.net profession and recipe import](STEP5-1.md) | Import professions, skill tiers, and recipes with their ingredients and outputs. |
| [5.2 Crafting conversion explorer](STEP5-2.md) | Browse the profession, skill tier, and recipe tree at `/crafting`. |
| [5.3 Recipe statistics page](STEP5-3.md) | Use cached item statistics to compare crafting cost, revenue, and profit by local hour. |
| [5.4 Recipes in the screener](STEP5-4.md) | Add a recipe results table to the existing commodity screener. |
| [5.5 Recipe links on item pages](STEP5-5.md) | Navigate from commodities to the recipes that produce or use them. |

## Shared Conventions

- Import the full recipe catalog for the existing WoW: Forever region even when recipes have no auction data. Use retained commodity observations in the selected auction house to decide which recipes to surface. Data for any ingredient or output can make a recipe worth showing. Profit estimates require enough data to calculate them.
- Carry the selected region and auction house across links between the explorer, screener, recipe pages, and item pages. Apply the existing eligibility rules when linking to an item page. [Step 4 item visibility](STEP4.md#item-visibility-and-reference-data)
- Follow the existing UTC, copper amount, and downloaded data conventions. Record implemented behavior in `STATE.md` after completing each milestone. [Project conventions](CONTEXT.md)

Trade execution, personal craft queues, inventory tracking, and accounting remain outside Step 5.
