using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrendHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VideoBrandedAndChannel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "channel",
                schema: "core",
                table: "video_source",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_branded",
                schema: "core",
                table: "video",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "channel",
                schema: "core",
                table: "video_source");

            migrationBuilder.DropColumn(
                name: "is_branded",
                schema: "core",
                table: "video");
        }
    }
}
