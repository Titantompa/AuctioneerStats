using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAuctionImportHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuctionImportCycles",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    StartedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    FinishedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuctionImportCycles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AuctionHouseImports",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CycleId = table.Column<long>(type: "INTEGER", nullable: false),
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    Ruleset = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseName = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    HttpStatus = table.Column<int>(type: "INTEGER", nullable: true),
                    ListingsProcessed = table.Column<int>(type: "INTEGER", nullable: true),
                    ObservationsSaved = table.Column<int>(type: "INTEGER", nullable: true),
                    DownloadBytes = table.Column<long>(type: "INTEGER", nullable: true),
                    ElapsedMilliseconds = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuctionHouseImports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuctionHouseImports_AuctionImportCycles_CycleId",
                        column: x => x.CycleId,
                        principalTable: "AuctionImportCycles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuctionHouseImports_CycleId",
                table: "AuctionHouseImports",
                column: "CycleId");

            migrationBuilder.CreateIndex(
                name: "IX_AuctionImportCycles_StartedUtc_Id",
                table: "AuctionImportCycles",
                columns: new[] { "StartedUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuctionHouseImports");

            migrationBuilder.DropTable(
                name: "AuctionImportCycles");
        }
    }
}
