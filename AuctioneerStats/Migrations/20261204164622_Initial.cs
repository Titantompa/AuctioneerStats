using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuctioneerStats.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Factions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Factions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ImportedFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FileHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    OriginalFileName = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    ImportedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    EarliestScannedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LatestScannedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    RecordsImported = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportedFiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AuctionEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FactionId = table.Column<int>(type: "INTEGER", nullable: false),
                    ImportedFileId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemName = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    ItemType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ItemSubType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ItemLevel = table.Column<int>(type: "INTEGER", nullable: false),
                    Quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    Price = table.Column<long>(type: "INTEGER", nullable: false),
                    MinBid = table.Column<long>(type: "INTEGER", nullable: false),
                    BuyoutPrice = table.Column<long>(type: "INTEGER", nullable: false),
                    RawJsonTuple = table.Column<string>(type: "TEXT", nullable: true),
                    ScannedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    SellerName = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuctionEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuctionEntries_Factions_FactionId",
                        column: x => x.FactionId,
                        principalTable: "Factions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AuctionEntries_ImportedFiles_ImportedFileId",
                        column: x => x.ImportedFileId,
                        principalTable: "ImportedFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_FactionId_ItemId_ScannedAt",
                table: "AuctionEntries",
                columns: new[] { "FactionId", "ItemId", "ScannedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_ImportedFileId",
                table: "AuctionEntries",
                column: "ImportedFileId");

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_ItemType",
                table: "AuctionEntries",
                column: "ItemType",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_Price",
                table: "AuctionEntries",
                column: "Price",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_Quantity",
                table: "AuctionEntries",
                column: "Quantity",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_ScannedAt",
                table: "AuctionEntries",
                column: "ScannedAt",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_Factions_Name",
                table: "Factions",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportedFiles_FileHash",
                table: "ImportedFiles",
                column: "FileHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuctionEntries");

            migrationBuilder.DropTable(
                name: "Factions");

            migrationBuilder.DropTable(
                name: "ImportedFiles");
        }
    }
}
