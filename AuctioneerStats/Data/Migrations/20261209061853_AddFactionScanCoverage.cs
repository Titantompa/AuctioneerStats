using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuctioneerStats.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFactionScanCoverage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FactionScanCoverages",
                columns: table => new
                {
                    FactionId = table.Column<int>(type: "INTEGER", nullable: false),
                    ImportedFileId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FactionScanCoverages", x => new { x.FactionId, x.ImportedFileId });
                    table.ForeignKey(
                        name: "FK_FactionScanCoverages_Factions_FactionId",
                        column: x => x.FactionId,
                        principalTable: "Factions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FactionScanCoverages_ImportedFiles_ImportedFileId",
                        column: x => x.ImportedFileId,
                        principalTable: "ImportedFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FactionScanCoverages_ImportedFileId",
                table: "FactionScanCoverages",
                column: "ImportedFileId");

            migrationBuilder.Sql("""
                INSERT INTO "FactionScanCoverages" ("FactionId", "ImportedFileId")
                SELECT DISTINCT entry."FactionId", entry."ImportedFileId"
                FROM "AuctionEntries" AS entry
                INNER JOIN "ImportedFiles" AS file ON file."Id" = entry."ImportedFileId"
                WHERE file."Succeeded" = 1;

                UPDATE "ImportedFiles" AS file
                SET "LatestScannedAt" = (
                    SELECT MAX(entry."LastScannedTimestamp")
                    FROM "AuctionEntries" AS entry
                    WHERE entry."ImportedFileId" = file."Id"
                )
                WHERE file."Succeeded" = 1 AND file."LatestScannedAt" IS NULL
                    AND EXISTS (
                        SELECT 1 FROM "FactionScanCoverages" AS coverage
                        WHERE coverage."ImportedFileId" = file."Id"
                    );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FactionScanCoverages");
        }
    }
}
