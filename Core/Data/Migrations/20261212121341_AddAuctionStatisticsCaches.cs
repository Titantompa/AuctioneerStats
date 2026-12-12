using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAuctionStatisticsCaches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuctionHouses",
                columns: table => new
                {
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    HouseId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuctionHouses", x => new { x.Region, x.HouseId });
                });

            migrationBuilder.Sql("""
                INSERT INTO AuctionHouses (Region, HouseId)
                SELECT DISTINCT Region, HouseId FROM CommoditySnapshots;
                """);

            migrationBuilder.CreateTable(
                name: "ItemTimeSlotStatCache",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    HouseId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    StartUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    MinimumUnitPriceCopper = table.Column<long>(type: "INTEGER", nullable: false),
                    P5UnitPriceCopper = table.Column<long>(type: "INTEGER", nullable: false),
                    P25UnitPriceCopper = table.Column<long>(type: "INTEGER", nullable: false),
                    MedianUnitPriceCopper = table.Column<long>(type: "INTEGER", nullable: false),
                    SnapshotCount = table.Column<int>(type: "INTEGER", nullable: false),
                    AvgListedUnits = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemTimeSlotStatCache", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItemTimeSlotStatCache_AuctionHouses_Region_HouseId",
                        columns: x => new { x.Region, x.HouseId },
                        principalTable: "AuctionHouses",
                        principalColumns: new[] { "Region", "HouseId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ScreenerSlotStatCache",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    HouseId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    StartUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LowestHourlyP5Copper = table.Column<long>(type: "INTEGER", nullable: false),
                    HighestHourlyP5Copper = table.Column<long>(type: "INTEGER", nullable: false),
                    SpreadPercentage = table.Column<decimal>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScreenerSlotStatCache", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ScreenerSlotStatCache_AuctionHouses_Region_HouseId",
                        columns: x => new { x.Region, x.HouseId },
                        principalTable: "AuctionHouses",
                        principalColumns: new[] { "Region", "HouseId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ItemTimeSlotStatCache_Region_HouseId_ItemId_StartUtc_EndUtc",
                table: "ItemTimeSlotStatCache",
                columns: new[] { "Region", "HouseId", "ItemId", "StartUtc", "EndUtc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScreenerSlotStatCache_Region_HouseId_ItemId_StartUtc_EndUtc",
                table: "ScreenerSlotStatCache",
                columns: new[] { "Region", "HouseId", "ItemId", "StartUtc", "EndUtc" },
                unique: true);

            RebuildCommodityHistory(migrationBuilder, requireAuctionHouse: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ItemTimeSlotStatCache");

            migrationBuilder.DropTable(
                name: "ScreenerSlotStatCache");

            RebuildCommodityHistory(migrationBuilder, requireAuctionHouse: false);

            migrationBuilder.DropTable(
                name: "AuctionHouses");
        }

        private static void RebuildCommodityHistory(MigrationBuilder migrationBuilder, bool requireAuctionHouse)
        {
            // Rebuild both tables in one transaction with foreign keys enabled.
            migrationBuilder.CreateTable(
                name: "NewCommoditySnapshots",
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
                    if (requireAuctionHouse)
                    {
                        table.ForeignKey(
                            name: "FK_CommoditySnapshots_AuctionHouses_Region_HouseId",
                            columns: x => new { x.Region, x.HouseId },
                            principalTable: "AuctionHouses",
                            principalColumns: new[] { "Region", "HouseId" },
                            onDelete: ReferentialAction.Restrict);
                    }
                });

            migrationBuilder.CreateTable(
                name: "NewCommodityObservations",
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
                        principalTable: "NewCommoditySnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""
                INSERT INTO NewCommoditySnapshots (Id, Region, Ruleset, HouseId, HouseName, DownloadedUtc, UpstreamSnapshotUtc, ETag)
                SELECT Id, Region, Ruleset, HouseId, HouseName, DownloadedUtc, UpstreamSnapshotUtc, ETag FROM CommoditySnapshots;

                UPDATE sqlite_sequence
                SET seq = MAX(seq, COALESCE((SELECT seq FROM sqlite_sequence WHERE name = 'CommoditySnapshots'), 0))
                WHERE name = 'NewCommoditySnapshots';

                INSERT INTO NewCommodityObservations (SnapshotId, ItemId, UnitPriceCopper, Quantity)
                SELECT SnapshotId, ItemId, UnitPriceCopper, Quantity FROM CommodityObservations;

                DROP TABLE CommodityObservations;
                DROP TABLE CommoditySnapshots;
                ALTER TABLE NewCommoditySnapshots RENAME TO CommoditySnapshots;
                ALTER TABLE NewCommodityObservations RENAME TO CommodityObservations;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_CommoditySnapshots_DownloadedUtc",
                table: "CommoditySnapshots",
                column: "DownloadedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_CommoditySnapshots_Region_HouseId_DownloadedUtc",
                table: "CommoditySnapshots",
                columns: new[] { "Region", "HouseId", "DownloadedUtc" });
        }
    }
}
