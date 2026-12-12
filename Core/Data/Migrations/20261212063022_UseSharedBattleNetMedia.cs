using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class UseSharedBattleNetMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BattleNetMedia",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    MediaType = table.Column<string>(type: "TEXT", nullable: false),
                    MediaId = table.Column<long>(type: "INTEGER", nullable: false),
                    IconUrl = table.Column<string>(type: "TEXT", nullable: true),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetMedia", x => new { x.Namespace, x.Locale, x.MediaType, x.MediaId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetMedia_DownloadedUtc",
                table: "BattleNetMedia",
                column: "DownloadedUtc");

            migrationBuilder.Sql("""
                INSERT INTO BattleNetMedia (Namespace, Locale, MediaType, MediaId, IconUrl, DownloadedUtc)
                SELECT Namespace, Locale, 'item', MediaId, IconUrl, DownloadedUtc
                FROM (
                    SELECT *, ROW_NUMBER() OVER (
                        PARTITION BY Namespace, Locale, MediaId
                        ORDER BY (IconUrl IS NOT NULL AND IconUrl <> '') DESC, DownloadedUtc DESC, ItemId
                    ) AS Rank
                    FROM BattleNetItemIcons
                    WHERE MediaId IS NOT NULL
                )
                WHERE Rank = 1;
                """);

            migrationBuilder.DropTable(name: "BattleNetItemIcons");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BattleNetItemIcons",
                columns: table => new
                {
                    Namespace = table.Column<string>(type: "TEXT", nullable: false),
                    Locale = table.Column<string>(type: "TEXT", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    IconUrl = table.Column<string>(type: "TEXT", nullable: true),
                    MediaId = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleNetItemIcons", x => new { x.Namespace, x.Locale, x.ItemId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_BattleNetItemIcons_DownloadedUtc",
                table: "BattleNetItemIcons",
                column: "DownloadedUtc");

            migrationBuilder.Sql("""
                INSERT INTO BattleNetItemIcons (Namespace, Locale, ItemId, DownloadedUtc, IconUrl, MediaId)
                SELECT item.Namespace, item.Locale, item.ItemId, media.DownloadedUtc, media.IconUrl, media.MediaId
                FROM BattleNetItems AS item
                JOIN BattleNetMedia AS media
                    ON media.Namespace = item.Namespace AND media.Locale = item.Locale
                        AND media.MediaType = 'item' AND media.MediaId = item.MediaId;
                """);

            migrationBuilder.DropTable(name: "BattleNetMedia");
        }
    }
}
