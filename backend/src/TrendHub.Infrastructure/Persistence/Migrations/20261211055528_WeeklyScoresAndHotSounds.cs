using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrendHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WeeklyScoresAndHotSounds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_new",
                schema: "analytics",
                table: "weekly_hot_sound",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "video_plays",
                schema: "analytics",
                table: "weekly_hot_sound",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "video_score_weekly",
                schema: "analytics",
                columns: table => new
                {
                    week = table.Column<DateOnly>(type: "date", nullable: false),
                    video_id = table.Column<string>(type: "text", nullable: false),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    plays = table.Column<long>(type: "bigint", nullable: false),
                    likes = table.Column<long>(type: "bigint", nullable: false),
                    comments = table.Column<long>(type: "bigint", nullable: false),
                    shares = table.Column<long>(type: "bigint", nullable: false),
                    saves = table.Column<long>(type: "bigint", nullable: false),
                    age_hours = table.Column<double>(type: "double precision", nullable: false),
                    velocity = table.Column<double>(type: "double precision", nullable: false),
                    velocity_from_delta = table.Column<bool>(type: "boolean", nullable: false),
                    engagement = table.Column<double>(type: "double precision", nullable: false),
                    score = table.Column<double>(type: "double precision", nullable: false),
                    eligible = table.Column<bool>(type: "boolean", nullable: false),
                    rank = table.Column<int>(type: "integer", nullable: true),
                    computed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_video_score_weekly", x => new { x.week, x.video_id });
                    table.ForeignKey(
                        name: "fk_video_score_weekly_video_video_id",
                        column: x => x.video_id,
                        principalSchema: "core",
                        principalTable: "video",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_video_score_weekly_video_id",
                schema: "analytics",
                table: "video_score_weekly",
                column: "video_id");

            migrationBuilder.CreateIndex(
                name: "ix_video_score_weekly_week_rank",
                schema: "analytics",
                table: "video_score_weekly",
                columns: new[] { "week", "rank" });

            // DỮ LIỆU (không chỉ cấu trúc): trước Bước 5 job video không ghi bài nhạc vào core.sound
            // → 338/346 bài video dùng không có tên. Lấy lại từ JSON gốc đã lưu (nguyên tắc "lưu raw trước"),
            // KHÔNG tốn tiền Apify. "on conflict do nothing": bài đã có (từ chart, dữ liệu tốt hơn) giữ nguyên.
            // Chạy lại migration trên DB trống: không có raw → câu này không làm gì.
            migrationBuilder.Sql("""
                insert into core.sound (music_id, title, author_name, duration_s, is_original, first_seen, last_seen)
                select distinct on (p.payload_json->>'musicId')
                       p.payload_json->>'musicId',
                       nullif(p.payload_json->>'musicTitle', ''),
                       nullif(p.payload_json->>'musicAuthor', ''),
                       case when jsonb_typeof(p.payload_json->'musicDuration') = 'number'
                            then (p.payload_json->>'musicDuration')::numeric::int end,
                       case when jsonb_typeof(p.payload_json->'musicOriginal') = 'boolean'
                            then (p.payload_json->>'musicOriginal')::boolean end,
                       min(p.observed_at) over (partition by p.payload_json->>'musicId'),
                       max(p.observed_at) over (partition by p.payload_json->>'musicId')
                from raw.vendor_payload p
                where p.source = 'nextgensda'
                  and p.payload_json->>'dataType' = 'video'
                  and coalesce(p.payload_json->>'musicId', '') <> ''
                order by p.payload_json->>'musicId', p.observed_at desc
                on conflict (music_id) do nothing;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "video_score_weekly",
                schema: "analytics");

            migrationBuilder.DropColumn(
                name: "is_new",
                schema: "analytics",
                table: "weekly_hot_sound");

            migrationBuilder.DropColumn(
                name: "video_plays",
                schema: "analytics",
                table: "weekly_hot_sound");
        }
    }
}
