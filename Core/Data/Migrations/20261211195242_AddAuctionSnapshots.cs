using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAuctionSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuctionHouseIndexes",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    Ruleset = table.Column<int>(type: "INTEGER", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuctionHouseIndexes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CommoditySnapshots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    Ruleset = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseName = table.Column<string>(type: "TEXT", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpstreamSnapshotUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ETag = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommoditySnapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AuctionHouseIndexEntry",
                columns: table => new
                {
                    IndexId = table.Column<long>(type: "INTEGER", nullable: false),
                    HouseId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuctionHouseIndexEntry", x => new { x.IndexId, x.HouseId });
                    table.ForeignKey(
                        name: "FK_AuctionHouseIndexEntry_AuctionHouseIndexes_IndexId",
                        column: x => x.IndexId,
                        principalTable: "AuctionHouseIndexes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CommodityObservations",
                columns: table => new
                {
                    SnapshotId = table.Column<long>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    UnitPriceCopper = table.Column<long>(type: "INTEGER", nullable: false),
                    Quantity = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommodityObservations", x => new { x.SnapshotId, x.ItemId, x.UnitPriceCopper });
                    table.ForeignKey(
                        name: "FK_CommodityObservations_CommoditySnapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "CommoditySnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuctionHouseIndexes_DownloadedUtc",
                table: "AuctionHouseIndexes",
                column: "DownloadedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AuctionHouseIndexes_Region_Ruleset_DownloadedUtc",
                table: "AuctionHouseIndexes",
                columns: new[] { "Region", "Ruleset", "DownloadedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CommoditySnapshots_DownloadedUtc",
                table: "CommoditySnapshots",
                column: "DownloadedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_CommoditySnapshots_Region_HouseId_DownloadedUtc",
                table: "CommoditySnapshots",
                columns: new[] { "Region", "HouseId", "DownloadedUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuctionHouseIndexEntry");

            migrationBuilder.DropTable(
                name: "CommodityObservations");

            migrationBuilder.DropTable(
                name: "AuctionHouseIndexes");

            migrationBuilder.DropTable(
                name: "CommoditySnapshots");
        }
    }
}
