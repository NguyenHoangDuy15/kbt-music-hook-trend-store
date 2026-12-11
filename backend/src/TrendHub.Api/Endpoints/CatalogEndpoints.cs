using Npgsql;

namespace TrendHub.Api.Endpoints;

/// <summary>
/// "Kho có gì": liệt kê mọi bảng trong 3 schema, số dòng, các cột và kiểu dữ liệu.
/// Đọc thẳng từ catalog của Postgres (information_schema) → thêm bảng mới là tự hiện, không sửa code.
/// </summary>
public static class CatalogEndpoints
{
    public record ColumnInfo(string Name, string Type, bool Nullable);
    public record TableInfo(string Schema, string Table, long RowCount, string? Description, ColumnInfo[] Columns);

    // Mô tả ngắn cho người xem (sẽ hiện trên trang "Kho có gì" ở frontend)
    private static readonly Dictionary<string, string> Descriptions = new()
    {
        ["raw.ingest_run"] = "Mỗi lần chạy actor Apify: input, trạng thái, số item, chi phí USD",
        ["raw.vendor_payload"] = "JSON gốc từng item vendor trả về (giữ 90 ngày)",
        ["core.seed"] = "Hashtag / từ khóa / sound dùng để tìm video",
        ["core.author"] = "Creator TikTok",
        ["core.sound"] = "Bài nhạc / sound (khóa music_id), cờ dùng thương mại",
        ["core.sound_chart_entry"] = "Hạng Top 50 / Viral 50 US theo thời điểm",
        ["core.video"] = "Video TikTok US (mỗi video 1 dòng, đã chống trùng; cờ quảng cáo / thương mại / bài ảnh)",
        ["core.video_hashtag"] = "Hashtag của từng video",
        ["core.video_source"] = "Video được thấy ở run nào, từ seed nào, qua kênh nào (feed/search/hashtag/sound)",
        ["core.video_snapshot"] = "View/like/comment/share/save theo thời điểm",
        ["core.media_asset"] = "File đã lưu trong S3 (MP4, khung hình, ảnh bìa)",
        ["analytics.weekly_hot_sound"] = "150 bài hot mỗi tuần",
        ["analytics.video_analysis"] = "Claude phân tích hook / format / style",
        ["analytics.hook_embedding"] = "Vector nhúng câu hook (pgvector)",
        ["analytics.hook_cluster"] = "Cụm hook hằng tuần",
        ["analytics.hook_cluster_member"] = "Video thuộc cụm nào + tọa độ bản đồ",
        ["analytics.style_dictionary_entry"] = "Từ điển style / hook cho người làm video",
    };

    public static void MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/catalog", async (NpgsqlDataSource db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);

            // query_to_xml: mẹo đếm CHÍNH XÁC số dòng của từng bảng trong 1 câu SQL.
            // (Khi bảng lên hàng triệu dòng, đổi sang ước lượng pg_class.reltuples cho nhanh.)
            const string sql = """
                select t.table_schema, t.table_name,
                       (xpath('/row/c/text()', query_to_xml(
                           format('select count(*) as c from %I.%I', t.table_schema, t.table_name),
                           false, true, '')))[1]::text::bigint as row_count,
                       array_agg(c.column_name::text order by c.ordinal_position) as col_names,
                       array_agg(case when c.data_type = 'USER-DEFINED' then c.udt_name
                                      when c.data_type = 'ARRAY' then ltrim(c.udt_name, '_') || '[]'
                                      else c.data_type end::text order by c.ordinal_position) as col_types,
                       array_agg((c.is_nullable = 'YES') order by c.ordinal_position) as col_nullable
                from information_schema.tables t
                join information_schema.columns c
                  on c.table_schema = t.table_schema and c.table_name = t.table_name
                where t.table_schema in ('raw', 'core', 'analytics') and t.table_type = 'BASE TABLE'
                group by t.table_schema, t.table_name
                order by t.table_schema, t.table_name
                """;

            await using var cmd = new NpgsqlCommand(sql, conn);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var result = new List<TableInfo>();
            while (await r.ReadAsync(ct))
            {
                var schema = r.GetString(0);
                var table = r.GetString(1);
                var names = r.GetFieldValue<string[]>(3);
                var types = r.GetFieldValue<string[]>(4);
                var nullable = r.GetFieldValue<bool[]>(5);
                result.Add(new TableInfo(schema, table, r.GetInt64(2),
                    Descriptions.GetValueOrDefault($"{schema}.{table}"),
                    names.Select((n, i) => new ColumnInfo(n, types[i], nullable[i])).ToArray()));
            }
            return Results.Ok(result);
        })
        .WithName("GetCatalog")
        .WithTags("Catalog")
        .WithSummary("Danh sách bảng trong kho, số dòng và cột");
    }
}
