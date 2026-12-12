using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBattleNetItemClasses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BattleNetItemClasses",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    ClassId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SubclassesLoaded = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetItemClasses", x => new { x.Namespace, x.Locale, x.ClassId });
                });

            migrationBuilder.CreateTable(
                name: "BattleNetItemSubclasses",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    ClassId = table.Column<int>(type: "INTEGER", nullable: false),
                    SubclassId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetItemSubclasses", x => new { x.Namespace, x.Locale, x.ClassId, x.SubclassId });
                    table.ForeignKey(
                        name: "FK_BattleNetItemSubclasses_BattleNetItemClasses_Namespace_Locale_ClassId",
                        columns: x => new { x.Namespace, x.Locale, x.ClassId },
                        principalTable: "BattleNetItemClasses",
                        principalColumns: new[] { "Namespace", "Locale", "ClassId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetItemClasses_DownloadedUtc",
                table: "BattleNetItemClasses",
                column: "DownloadedUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BattleNetItemSubclasses");

            migrationBuilder.DropTable(
                name: "BattleNetItemClasses");
        }
    }
}
