using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Core.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261214173300_RemoveRecipesWithUnknownItems")]
public sealed class RemoveRecipesWithUnknownItems : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM BattleNetRecipes
            WHERE EXISTS (
                SELECT 1
                FROM BattleNetRecipeItems AS row
                WHERE row.Namespace = BattleNetRecipes.Namespace
                    AND row.Locale = BattleNetRecipes.Locale
                    AND row.RecipeId = BattleNetRecipes.RecipeId
                    AND NOT EXISTS (
                        SELECT 1
                        FROM BattleNetItems AS item
                        WHERE item.Namespace = row.Namespace
                            AND item.Locale = row.Locale
                            AND item.ItemId = row.ItemId
                    )
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The importer can fetch the removed definitions again through their tier memberships.
    }
}
