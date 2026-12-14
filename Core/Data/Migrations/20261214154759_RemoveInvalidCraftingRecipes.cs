using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Core.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261214154759_RemoveInvalidCraftingRecipes")]
public sealed class RemoveInvalidCraftingRecipes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM BattleNetRecipes
            WHERE NOT EXISTS (
                SELECT 1
                FROM BattleNetRecipeItems AS ingredient
                WHERE ingredient.Namespace = BattleNetRecipes.Namespace
                    AND ingredient.Locale = BattleNetRecipes.Locale
                    AND ingredient.RecipeId = BattleNetRecipes.RecipeId
                    AND ingredient.Kind = 0
            ) OR EXISTS (
                SELECT 1
                FROM BattleNetRecipeItems AS item
                WHERE item.Namespace = BattleNetRecipes.Namespace
                    AND item.Locale = BattleNetRecipes.Locale
                    AND item.RecipeId = BattleNetRecipes.RecipeId
                    AND (CAST(item.Quantity AS NUMERIC) <= 0
                        OR CAST(item.MinimumQuantity AS NUMERIC) <= 0
                        OR CAST(item.MaximumQuantity AS NUMERIC) <= 0)
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The importer can fetch the removed definitions again through their tier memberships.
    }
}
