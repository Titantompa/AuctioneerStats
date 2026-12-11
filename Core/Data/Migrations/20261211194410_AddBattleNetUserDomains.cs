using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBattleNetUserDomains : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BattleNetUserDomains",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    Ruleset = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetUserDomains", x => new { x.UserId, x.Region, x.Ruleset });
                    table.ForeignKey(
                        name: "FK_BattleNetUserDomains_BattleNetUser_UserId",
                        column: x => x.UserId,
                        principalTable: "BattleNetUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetUserDomains_Region_Ruleset",
                table: "BattleNetUserDomains",
                columns: new[] { "Region", "Ruleset" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BattleNetUserDomains");
        }
    }
}
