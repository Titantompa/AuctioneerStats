using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuctioneerStats.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddItemTimeSlotStatCache : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ItemTimeSlotStatCaches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FactionId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    StartUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    MinUnitPrice = table.Column<long>(type: "INTEGER", nullable: true),
                    P5UnitPrice = table.Column<long>(type: "INTEGER", nullable: true),
                    P25UnitPrice = table.Column<long>(type: "INTEGER", nullable: true),
                    MedianUnitPrice = table.Column<long>(type: "INTEGER", nullable: true),
                    SnapshotCount = table.Column<int>(type: "INTEGER", nullable: true),
                    AvgListedUnits = table.Column<double>(type: "REAL", nullable: true),
                    LowestHourlyP5UnitPrice = table.Column<long>(type: "INTEGER", nullable: true),
                    HighestHourlyP5UnitPrice = table.Column<long>(type: "INTEGER", nullable: true),
                    SpreadPercentage = table.Column<decimal>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemTimeSlotStatCaches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItemTimeSlotStatCaches_Factions_FactionId",
                        column: x => x.FactionId,
                        principalTable: "Factions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ItemTimeSlotStatCaches_FactionId_ItemId_StartUtc_EndUtc",
                table: "ItemTimeSlotStatCaches",
                columns: new[] { "FactionId", "ItemId", "StartUtc", "EndUtc" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ItemTimeSlotStatCaches");
        }
    }
}
