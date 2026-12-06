using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuctioneerStats.Data.Migrations
{
    /// <inheritdoc />
    public partial class TrackImportOutcomes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ImportedFiles_FileHash",
                table: "ImportedFiles");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ImportedFiles_FileHash",
                table: "ImportedFiles");

            migrationBuilder.AlterColumn<DateTime>(
                name: "LatestScannedAt",
                table: "ImportedFiles",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<string>(
                name: "FileVersion",
                table: "ImportedFiles",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<string>(
                name: "FileHash",
                table: "ImportedFiles",
                type: "TEXT",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 64);

            migrationBuilder.AlterColumn<DateTime>(
                name: "EarliestScannedAt",
                table: "ImportedFiles",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "TEXT");

            migrationBuilder.AddColumn<bool>(
                name: "Succeeded",
                table: "ImportedFiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportedFiles_FileHash",
                table: "ImportedFiles",
                column: "FileHash",
                unique: true,
                filter: "\"Succeeded\" = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ImportedFiles_FileHash",
                table: "ImportedFiles",
                sql: "\"FileHash\" IS NULL AND \"Succeeded\" = 0 OR \"FileHash\" IS NOT NULL AND length(\"FileHash\") = 64 AND \"FileHash\" NOT GLOB '*[^0-9A-F]*'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The earlier schema can represent only one completed import per file hash.
            migrationBuilder.Sql("DELETE FROM \"ImportedFiles\" WHERE \"Succeeded\" = 0");

            migrationBuilder.DropIndex(
                name: "IX_ImportedFiles_FileHash",
                table: "ImportedFiles");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ImportedFiles_FileHash",
                table: "ImportedFiles");

            migrationBuilder.DropColumn(
                name: "Succeeded",
                table: "ImportedFiles");

            migrationBuilder.AlterColumn<DateTime>(
                name: "LatestScannedAt",
                table: "ImportedFiles",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified),
                oldClrType: typeof(DateTime),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "FileVersion",
                table: "ImportedFiles",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "FileHash",
                table: "ImportedFiles",
                type: "TEXT",
                maxLength: 64,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTime>(
                name: "EarliestScannedAt",
                table: "ImportedFiles",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified),
                oldClrType: typeof(DateTime),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportedFiles_FileHash",
                table: "ImportedFiles",
                column: "FileHash",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ImportedFiles_FileHash",
                table: "ImportedFiles",
                sql: "length(\"FileHash\") = 64 AND \"FileHash\" NOT GLOB '*[^0-9A-F]*'");
        }
    }
}
