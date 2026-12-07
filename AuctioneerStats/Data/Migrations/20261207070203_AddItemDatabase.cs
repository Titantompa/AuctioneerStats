using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuctioneerStats.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddItemDatabase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ItemDataId",
                table: "AuctionEntries",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ImportedItemDatabases",
                columns: table => new
                {
                    Fingerprint = table.Column<string>(type: "TEXT", nullable: false),
                    Etag = table.Column<string>(type: "TEXT", nullable: true),
                    Timestamp = table.Column<DateTime>(type: "TEXT", nullable: false),
                    NumItems = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportedItemDatabases", x => x.Fingerprint);
                });

            migrationBuilder.CreateTable(
                name: "ItemData",
                columns: table => new
                {
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Class = table.Column<string>(type: "TEXT", nullable: false),
                    SubClass = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemData", x => x.ItemId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_ItemDataId",
                table: "AuctionEntries",
                column: "ItemDataId");

            migrationBuilder.AddForeignKey(
                name: "FK_AuctionEntries_ItemData_ItemDataId",
                table: "AuctionEntries",
                column: "ItemDataId",
                principalTable: "ItemData",
                principalColumn: "ItemId",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AuctionEntries_ItemData_ItemDataId",
                table: "AuctionEntries");

            migrationBuilder.DropTable(
                name: "ImportedItemDatabases");

            migrationBuilder.DropTable(
                name: "ItemData");

            migrationBuilder.DropIndex(
                name: "IX_AuctionEntries_ItemDataId",
                table: "AuctionEntries");

            migrationBuilder.DropColumn(
                name: "ItemDataId",
                table: "AuctionEntries");
        }
    }
}
