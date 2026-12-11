using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrendHub.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bước 6 — sửa DỮ LIỆU, không đổi cấu trúc bảng:
    /// 1) Video đang có link ảnh bìa HEIC (trình duyệt không xem được) → lấy "videoDynamicCover" (ảnh gốc
    ///    JPEG/WebP/PNG) trong JSON gốc mới nhất của video đó ở raw.vendor_payload. Không tốn tiền Apify.
    /// 2) Xóa dấu "đã chép" cũ (bản HEIC / chưa thu nhỏ) → CoverCopyJob chép lại thành JPEG 360px.
    ///    File cũ trong S3 thành rác; dọn bằng lệnh ghi trong docs/guide/06-frontend.md.
    /// Down: không làm gì (không có cách khôi phục link cũ, mà cũng không cần).
    /// </summary>
    public partial class BrowserFriendlyCovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                update core.video v
                set cover_url = latest.dynamic
                from (
                    select distinct on (p.payload_json->>'id')
                           p.payload_json->>'id' as video_id,
                           p.payload_json->>'videoDynamicCover' as dynamic
                    from raw.vendor_payload p
                    where p.source = 'nextgensda'
                      and coalesce(p.payload_json->>'videoDynamicCover', '') <> ''
                    order by p.payload_json->>'id', p.observed_at desc
                ) latest
                where latest.video_id = v.video_id
                  and v.cover_url ilike '%.heic%';
                """);
            migrationBuilder.Sql("delete from core.media_asset where kind = 'Cover';");
            migrationBuilder.Sql("update core.video set cover_key = null where cover_key is not null;");
            migrationBuilder.Sql("update core.sound set cover_key = null where cover_key is not null;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
