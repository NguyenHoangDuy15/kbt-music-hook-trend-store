using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrendHub.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bước 7: cột core.video.play_url (link MP4), bảng analytics.video_media_feature (ffmpeg + Whisper)
    /// và analytics.video_label (nhãn gắn tay để đo độ chính xác AI).
    /// Điền play_url cho video đã có từ JSON gốc mới nhất trong raw.vendor_payload (không tốn tiền Apify).
    /// </summary>
    public partial class MediaAnalysisFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "play_url",
                schema: "core",
                table: "video",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "video_label",
                schema: "analytics",
                columns: table => new
                {
                    video_id = table.Column<string>(type: "text", nullable: false),
                    hook_type_primary = table.Column<string>(type: "text", nullable: true),
                    format = table.Column<string>(type: "text", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    labeled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_video_label", x => x.video_id);
                    table.ForeignKey(
                        name: "fk_video_label_video_video_id",
                        column: x => x.video_id,
                        principalSchema: "core",
                        principalTable: "video",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "video_media_feature",
                schema: "analytics",
                columns: table => new
                {
                    video_id = table.Column<string>(type: "text", nullable: false),
                    duration_s = table.Column<double>(type: "double precision", nullable: true),
                    cut_count = table.Column<int>(type: "integer", nullable: false),
                    cuts_per_sec = table.Column<double>(type: "double precision", nullable: true),
                    pacing = table.Column<string>(type: "text", nullable: true),
                    has_audio = table.Column<bool>(type: "boolean", nullable: false),
                    transcript = table.Column<string>(type: "text", nullable: true),
                    transcript03s = table.Column<string>(type: "text", nullable: true),
                    speech_ratio = table.Column<double>(type: "double precision", nullable: true),
                    frame_keys = table.Column<string[]>(type: "text[]", nullable: false),
                    extractor_version = table.Column<string>(type: "text", nullable: false),
                    extracted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_video_media_feature", x => x.video_id);
                    table.ForeignKey(
                        name: "fk_video_media_feature_video_video_id",
                        column: x => x.video_id,
                        principalSchema: "core",
                        principalTable: "video",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_video_media_feature_pacing",
                schema: "analytics",
                table: "video_media_feature",
                column: "pacing");

            migrationBuilder.Sql("""
                update core.video v
                set play_url = latest.url
                from (
                    select distinct on (p.payload_json->>'id')
                           p.payload_json->>'id' as video_id,
                           coalesce(nullif(p.payload_json->>'videoPlayUrl', ''), nullif(p.payload_json->>'videoDownloadUrl', '')) as url
                    from raw.vendor_payload p
                    where p.source = 'nextgensda'
                      and coalesce(p.payload_json->>'videoPlayUrl', p.payload_json->>'videoDownloadUrl', '') <> ''
                    order by p.payload_json->>'id', p.observed_at desc
                ) latest
                where latest.video_id = v.video_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "video_label",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "video_media_feature",
                schema: "analytics");

            migrationBuilder.DropColumn(
                name: "play_url",
                schema: "core",
                table: "video");
        }
    }
}
