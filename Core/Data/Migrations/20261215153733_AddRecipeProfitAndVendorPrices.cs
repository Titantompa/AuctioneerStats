using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRecipeProfitAndVendorPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PricingCheckedUtc",
                table: "BattleNetItems",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PurchasePriceCopper",
                table: "BattleNetItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PurchaseQuantity",
                table: "BattleNetItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SellPriceCopper",
                table: "BattleNetItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RecipeProfitCache",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    RecipeId = table.Column<int>(type: "INTEGER", nullable: false),
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    HouseId = table.Column<int>(type: "INTEGER", nullable: false),
                    ViewKey = table.Column<string>(type: "TEXT", nullable: false),
                    CalculatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ResultJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecipeProfitCache", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecipeProfitCache_AuctionHouses_Region_HouseId",
                        columns: x => new { x.Region, x.HouseId },
                        principalTable: "AuctionHouses",
                        principalColumns: new[] { "Region", "HouseId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RecipeProfitCache_BattleNetRecipes_Namespace_Locale_RecipeId",
                        columns: x => new { x.Namespace, x.Locale, x.RecipeId },
                        principalTable: "BattleNetRecipes",
                        principalColumns: new[] { "Namespace", "Locale", "RecipeId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecipeProfitInterval",
                columns: table => new
                {
                    CacheId = table.Column<long>(type: "INTEGER", nullable: false),
                    StartUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecipeProfitInterval", x => new { x.CacheId, x.StartUtc });
                    table.ForeignKey(
                        name: "FK_RecipeProfitInterval_RecipeProfitCache_CacheId",
                        column: x => x.CacheId,
                        principalTable: "RecipeProfitCache",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecipeProfitItem",
                columns: table => new
                {
                    CacheId = table.Column<long>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecipeProfitItem", x => new { x.CacheId, x.ItemId });
                    table.ForeignKey(
                        name: "FK_RecipeProfitItem_RecipeProfitCache_CacheId",
                        column: x => x.CacheId,
                        principalTable: "RecipeProfitCache",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RecipeProfitCache_CalculatedUtc",
                table: "RecipeProfitCache",
                column: "CalculatedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_RecipeProfitCache_Namespace_Locale_RecipeId_Region_HouseId_ViewKey",
                table: "RecipeProfitCache",
                columns: new[] { "Namespace", "Locale", "RecipeId", "Region", "HouseId", "ViewKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecipeProfitCache_Region_HouseId",
                table: "RecipeProfitCache",
                columns: new[] { "Region", "HouseId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecipeProfitInterval");

            migrationBuilder.DropTable(
                name: "RecipeProfitItem");

            migrationBuilder.DropTable(
                name: "RecipeProfitCache");

            migrationBuilder.Sql("""
                ALTER TABLE BattleNetItems DROP COLUMN PricingCheckedUtc;
                ALTER TABLE BattleNetItems DROP COLUMN PurchasePriceCopper;
                ALTER TABLE BattleNetItems DROP COLUMN PurchaseQuantity;
                ALTER TABLE BattleNetItems DROP COLUMN SellPriceCopper;
                """);
        }
    }
}
