using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuctioneerStats.Data.Migrations
{
    /// <inheritdoc />
    public partial class SplitScreenerSlotStatCache : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Discard old cache rows so the new required columns cannot turn partial results into zero-valued statistics.
            migrationBuilder.Sql("DELETE FROM \"ItemTimeSlotStatCaches\";");

            migrationBuilder.DropColumn(
                name: "HighestHourlyP5UnitPrice",
                table: "ItemTimeSlotStatCaches");

            migrationBuilder.DropColumn(
                name: "LowestHourlyP5UnitPrice",
                table: "ItemTimeSlotStatCaches");

            migrationBuilder.DropColumn(
                name: "SpreadPercentage",
                table: "ItemTimeSlotStatCaches");

            migrationBuilder.AlterColumn<int>(
                name: "SnapshotCount",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "INTEGER",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "P5UnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "INTEGER",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "P25UnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "INTEGER",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "MinUnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "INTEGER",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "MedianUnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "INTEGER",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "AvgListedUnits",
                table: "ItemTimeSlotStatCaches",
                type: "REAL",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "REAL",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "ScreenerSlotStatCaches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FactionId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    StartUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LowestHourlyP5UnitPrice = table.Column<long>(type: "INTEGER", nullable: false),
                    HighestHourlyP5UnitPrice = table.Column<long>(type: "INTEGER", nullable: false),
                    SpreadPercentage = table.Column<decimal>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScreenerSlotStatCaches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ScreenerSlotStatCaches_Factions_FactionId",
                        column: x => x.FactionId,
                        principalTable: "Factions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScreenerSlotStatCaches_FactionId_ItemId_StartUtc_EndUtc",
                table: "ScreenerSlotStatCaches",
                columns: new[] { "FactionId", "ItemId", "StartUtc", "EndUtc" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ScreenerSlotStatCaches");

            migrationBuilder.AlterColumn<int>(
                name: "SnapshotCount",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            migrationBuilder.AlterColumn<long>(
                name: "P5UnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "INTEGER");

            migrationBuilder.AlterColumn<long>(
                name: "P25UnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "INTEGER");

            migrationBuilder.AlterColumn<long>(
                name: "MinUnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "INTEGER");

            migrationBuilder.AlterColumn<long>(
                name: "MedianUnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "INTEGER");

            migrationBuilder.AlterColumn<double>(
                name: "AvgListedUnits",
                table: "ItemTimeSlotStatCaches",
                type: "REAL",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "REAL");

            migrationBuilder.AddColumn<long>(
                name: "HighestHourlyP5UnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LowestHourlyP5UnitPrice",
                table: "ItemTimeSlotStatCaches",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SpreadPercentage",
                table: "ItemTimeSlotStatCaches",
                type: "TEXT",
                nullable: true);
        }
    }
}
