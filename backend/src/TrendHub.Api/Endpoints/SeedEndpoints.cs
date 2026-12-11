using Microsoft.EntityFrameworkCore;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Api.Endpoints;

/// <summary>
/// Seed = hashtag / từ khóa dùng để tìm video.
/// Nguồn tự động: HashtagTrendJob lấy top hashtag US 7 ngày từ Creative Center mỗi thứ 2 (Source=CreativeCenter).
/// Endpoint import dưới đây để THÊM seed tay (Source=Manual): seed tay luôn được ưu tiên và không bị job tắt.
/// </summary>
public static class SeedEndpoints
{
    public record SeedDto(long Id, string Kind, string Value, string Source, int? Rank, bool IsActive,
        DateTimeOffset FirstSeen, DateTimeOffset? LastUsed, int VideoCount);
    public record ImportResult(int Added, int Updated, int Deactivated, string[] Errors);

    public static void MapSeedEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/seeds").WithTags("Seeds");

        // GET /api/seeds — đang bật trước, rồi theo loại, rồi theo hạng. VideoCount = số video KHÁC NHAU
        // seed đó đã tìm ra (đếm trên core.video_source) → biết seed nào đáng giữ.
        g.MapGet("/", async (TrendHubDbContext db, CancellationToken ct) =>
        {
            var counts = await db.VideoSources.Where(s => s.SeedId != null)
                .GroupBy(s => s.SeedId!.Value).Select(x => new { x.Key, N = x.Select(s => s.VideoId).Distinct().Count() })
                .ToDictionaryAsync(x => x.Key, x => x.N, ct);
            var seeds = await db.Seeds.OrderByDescending(s => s.IsActive).ThenBy(s => s.Kind).ThenBy(s => s.Rank)
                .ToListAsync(ct);
            return seeds.Select(s => new SeedDto(s.Id, s.Kind.ToString(), s.Value, s.Source.ToString(), s.Rank,
                s.IsActive, s.FirstSeen, s.LastUsed, counts.GetValueOrDefault(s.Id)));
        })
        .WithSummary("Danh sách seed và số video mỗi seed đã tìm ra");

        // POST /api/seeds/import?replace=true — body là văn bản thô (CSV hoặc mỗi dòng 1 giá trị).
        // Upsert theo (kind, value): có rồi thì cập nhật nguồn/hạng và BẬT lại, chưa có thì thêm.
        g.MapPost("/import", async (HttpRequest req, TrendHubDbContext db, TimeProvider clock, bool? replace,
            CancellationToken ct) =>
        {
            using var reader = new StreamReader(req.Body);
            var parsed = SeedCsv.Parse(await reader.ReadToEndAsync(ct));
            if (parsed.Rows.Count == 0)
                return Results.BadRequest(new ImportResult(0, 0, 0, ["Không có dòng hợp lệ", .. parsed.Errors]));

            var now = clock.GetUtcNow();
            int added = 0, updated = 0, deactivated = 0;
            // Seed Sound do job nhạc tạo, không nhập tay → không đọc vào
            var existing = await db.Seeds.Where(s => s.Kind != SeedKind.Sound).ToListAsync(ct);
            var byKey = existing.ToDictionary(s => (s.Kind, s.Value));

            foreach (var r in parsed.Rows)
            {
                if (byKey.TryGetValue((r.Kind, r.Value), out var s)) updated++;
                else
                {
                    s = new Seed { Kind = r.Kind, Value = r.Value, FirstSeen = now };
                    db.Seeds.Add(s);
                    byKey[(r.Kind, r.Value)] = s;
                    added++;
                }
                s.Source = r.Source;
                s.Rank = r.Rank;
                s.IsActive = true;
            }

            // replace=true: danh sách tuần này THAY danh sách nhập tay tuần trước (seed cũ tắt, không xóa)
            if (replace == true)
            {
                var imported = parsed.Rows.Select(r => (r.Kind, r.Value)).ToHashSet();
                foreach (var s in existing.Where(s => s.Source == SeedSource.Manual && s.IsActive && !imported.Contains((s.Kind, s.Value))))
                {
                    s.IsActive = false;
                    deactivated++;
                }
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new ImportResult(added, updated, deactivated, parsed.Errors.ToArray()));
        })
        .Accepts<string>("text/csv", "text/plain")
        .WithSummary("Nhập seed từ CSV: kind,value,source,rank (hoặc mỗi dòng 1 hashtag/từ khóa)");
    }
}
