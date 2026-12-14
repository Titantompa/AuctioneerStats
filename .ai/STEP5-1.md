# Step 5.1 — Battle.net Profession and Recipe Import

Extend the Battle.net importer to download professions, skill tiers, and all recipes available for the app's existing WoW: Forever region. Store the catalog in SQLite with Battle.net IDs and the relationships between professions, tiers, recipes, ingredient items, and output items. Capture quantities supplied by Battle.net.

Catalog import covers recipes independently of whether the selected auction house has observations for their ingredients or outputs.

Track UTC download times for the catalog and purge expired data after 30 days through the existing cleanup job. When [Step 5.3](STEP5-3.md#recipe-profit-cache) adds the profit cache, invalidate the affected recipe's entries as part of committing a recipe update or removing an expired recipe.

During review, confirm the Forever endpoints and available fields, then specify the schema and refresh behavior.
