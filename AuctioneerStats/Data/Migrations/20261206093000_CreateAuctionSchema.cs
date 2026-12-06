using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuctioneerStats.Data.Migrations
{
    /// <inheritdoc />
    public partial class CreateAuctionSchema : Migration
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
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Factions", x => x.Id);
                    table.CheckConstraint("CK_Factions_Name", "\"Name\" IN ('_Alliance', '_Neutral', '_Horde')");
                });

            migrationBuilder.CreateTable(
                name: "ImportedFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FileHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    OriginalFileName = table.Column<string>(type: "TEXT", nullable: false),
                    FileSizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    ImportedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EarliestScannedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LatestScannedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RecordsImported = table.Column<int>(type: "INTEGER", nullable: false),
                    FileVersion = table.Column<string>(type: "TEXT", nullable: true),
                    Succeeded = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportedFiles", x => x.Id);
                    table.CheckConstraint("CK_ImportedFiles_FileHash",
                        "\"FileHash\" IS NULL AND \"Succeeded\" = 0 OR " +
                        "\"FileHash\" IS NOT NULL AND length(\"FileHash\") = 64 AND \"FileHash\" NOT GLOB '*[^0-9A-F]*'");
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
                    ItemName = table.Column<string>(type: "TEXT", nullable: false),
                    ItemType = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemSubType = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemLevel = table.Column<int>(type: "INTEGER", nullable: false),
                    Quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    Price = table.Column<long>(type: "INTEGER", nullable: false),
                    BuyoutPrice = table.Column<long>(type: "INTEGER", nullable: false),
                    ScannedTimestamp = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastScannedTimestamp = table.Column<DateTime>(type: "TEXT", nullable: false),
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
                name: "IX_AuctionEntries_FactionId_ItemId_LastScannedTimestamp",
                table: "AuctionEntries",
                columns: new[] { "FactionId", "ItemId", "LastScannedTimestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_ImportedFileId",
                table: "AuctionEntries",
                column: "ImportedFileId");

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_ItemType",
                table: "AuctionEntries",
                column: "ItemType");

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_LastScannedTimestamp",
                table: "AuctionEntries",
                column: "LastScannedTimestamp");

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_Price",
                table: "AuctionEntries",
                column: "Price");

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_Quantity",
                table: "AuctionEntries",
                column: "Quantity");

            migrationBuilder.CreateIndex(
                name: "IX_AuctionEntries_ScannedTimestamp",
                table: "AuctionEntries",
                column: "ScannedTimestamp");

            migrationBuilder.CreateIndex(
                name: "IX_Factions_Name",
                table: "Factions",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportedFiles_FileHash",
                table: "ImportedFiles",
                column: "FileHash",
                unique: true,
                filter: "\"Succeeded\" = 1");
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
