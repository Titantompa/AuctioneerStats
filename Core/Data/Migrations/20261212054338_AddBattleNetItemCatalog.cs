using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBattleNetItemCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BattleNetItemIcons",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    IconUrl = table.Column<string>(type: "TEXT", nullable: true),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetItemIcons", x => new { x.Namespace, x.Locale, x.ItemId });
                });

            migrationBuilder.CreateTable(
                name: "BattleNetItems",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    ClassId = table.Column<int>(type: "INTEGER", nullable: false),
                    SubclassId = table.Column<int>(type: "INTEGER", nullable: false),
                    Quality = table.Column<string>(type: "TEXT", nullable: false),
                    BaseItemLevel = table.Column<int>(type: "INTEGER", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetItems", x => new { x.Namespace, x.Locale, x.ItemId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetItemIcons_DownloadedUtc",
                table: "BattleNetItemIcons",
                column: "DownloadedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetItems_DownloadedUtc",
                table: "BattleNetItems",
                column: "DownloadedUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BattleNetItemIcons");

            migrationBuilder.DropTable(
                name: "BattleNetItems");
        }
    }
}
