using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuctioneerStats.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExpandItemDataMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM "ItemData";""");
            migrationBuilder.Sql("""DELETE FROM "ImportedItemDatabases";""");

            migrationBuilder.AddColumn<int>(
                name: "ItemLevel",
                table: "ItemData",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Quality",
                table: "ItemData",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ItemLevel",
                table: "ItemData");

            migrationBuilder.DropColumn(
                name: "Quality",
                table: "ItemData");
        }
    }
}
