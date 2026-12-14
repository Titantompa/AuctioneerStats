using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBattleNetCraftingCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BattleNetCraftingRetries",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    Resource = table.Column<string>(type: "TEXT", nullable: false),
                    RetryAfterUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AttemptedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetCraftingRetries", x => new { x.Namespace, x.Locale, x.Resource });
                });

            migrationBuilder.CreateTable(
                name: "BattleNetProfessionIndexes",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ProfessionIds = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetProfessionIndexes", x => new { x.Namespace, x.Locale });
                });

            migrationBuilder.CreateTable(
                name: "BattleNetProfessions",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    ProfessionId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetProfessions", x => new { x.Namespace, x.Locale, x.ProfessionId });
                });

            migrationBuilder.CreateTable(
                name: "BattleNetRecipes",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    RecipeId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetRecipes", x => new { x.Namespace, x.Locale, x.RecipeId });
                });

            migrationBuilder.CreateTable(
                name: "BattleNetSkillTiers",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    ProfessionId = table.Column<int>(type: "INTEGER", nullable: false),
                    SkillTierId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetSkillTiers", x => new { x.Namespace, x.Locale, x.ProfessionId, x.SkillTierId });
                });

            migrationBuilder.CreateTable(
                name: "BattleNetDiscoveredSkillTier",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    ProfessionId = table.Column<int>(type: "INTEGER", nullable: false),
                    SkillTierId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetDiscoveredSkillTier", x => new { x.Namespace, x.Locale, x.ProfessionId, x.SkillTierId });
                    table.ForeignKey(
                        name: "FK_BattleNetDiscoveredSkillTier_BattleNetProfessions_Namespace_Locale_ProfessionId",
                        columns: x => new { x.Namespace, x.Locale, x.ProfessionId },
                        principalTable: "BattleNetProfessions",
                        principalColumns: new[] { "Namespace", "Locale", "ProfessionId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BattleNetRecipeItems",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    RecipeId = table.Column<int>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Quantity = table.Column<decimal>(type: "TEXT", nullable: true),
                    MinimumQuantity = table.Column<decimal>(type: "TEXT", nullable: true),
                    MaximumQuantity = table.Column<decimal>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetRecipeItems", x => new { x.Namespace, x.Locale, x.RecipeId, x.Position });
                    table.ForeignKey(
                        name: "FK_BattleNetRecipeItems_BattleNetRecipes_Namespace_Locale_RecipeId",
                        columns: x => new { x.Namespace, x.Locale, x.RecipeId },
                        principalTable: "BattleNetRecipes",
                        principalColumns: new[] { "Namespace", "Locale", "RecipeId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BattleNetSkillTierRecipes",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    ProfessionId = table.Column<int>(type: "INTEGER", nullable: false),
                    SkillTierId = table.Column<int>(type: "INTEGER", nullable: false),
                    RecipeId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetSkillTierRecipes", x => new { x.Namespace, x.Locale, x.ProfessionId, x.SkillTierId, x.RecipeId });
                    table.ForeignKey(
                        name: "FK_BattleNetSkillTierRecipes_BattleNetSkillTiers_Namespace_Locale_ProfessionId_SkillTierId",
                        columns: x => new { x.Namespace, x.Locale, x.ProfessionId, x.SkillTierId },
                        principalTable: "BattleNetSkillTiers",
                        principalColumns: new[] { "Namespace", "Locale", "ProfessionId", "SkillTierId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetCraftingRetries_AttemptedUtc",
                table: "BattleNetCraftingRetries",
                column: "AttemptedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetProfessionIndexes_DownloadedUtc",
                table: "BattleNetProfessionIndexes",
                column: "DownloadedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetProfessions_DownloadedUtc",
                table: "BattleNetProfessions",
                column: "DownloadedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetRecipeItems_Namespace_Locale_ItemId",
                table: "BattleNetRecipeItems",
                columns: new[] { "Namespace", "Locale", "ItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetRecipes_DownloadedUtc",
                table: "BattleNetRecipes",
                column: "DownloadedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetSkillTierRecipes_Namespace_Locale_RecipeId",
                table: "BattleNetSkillTierRecipes",
                columns: new[] { "Namespace", "Locale", "RecipeId" });

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetSkillTiers_DownloadedUtc",
                table: "BattleNetSkillTiers",
                column: "DownloadedUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BattleNetCraftingRetries");

            migrationBuilder.DropTable(
                name: "BattleNetDiscoveredSkillTier");

            migrationBuilder.DropTable(
                name: "BattleNetProfessionIndexes");

            migrationBuilder.DropTable(
                name: "BattleNetRecipeItems");

            migrationBuilder.DropTable(
                name: "BattleNetSkillTierRecipes");

            migrationBuilder.DropTable(
                name: "BattleNetProfessions");

            migrationBuilder.DropTable(
                name: "BattleNetRecipes");

            migrationBuilder.DropTable(
                name: "BattleNetSkillTiers");
        }
    }
}
