using Microsoft.EntityFrameworkCore;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Api.Endpoints;

/// <summary>
/// Cho HỆ THỐNG KHÁC kéo dữ liệu về (đồng bộ tăng dần). Cách dùng:
///   1. Lần đầu gọi không tham số → nhận trang đầu + "next".
///   2. Gọi lại kèm đúng các giá trị trong "next" cho tới khi hasMore = false.
///   3. Lưu "next" cuối cùng lại; lần đồng bộ sau (vd mỗi giờ / mỗi tuần) bắt đầu từ đó → chỉ nhận phần MỚI hoặc VỪA ĐỔI.
/// Sắp theo (mốc thời gian, id) — "keyset pagination": không lệch trang khi có dữ liệu mới chen vào giữa lúc đang kéo,
/// và nhanh như nhau dù ở trang 1 hay trang 1000 (khác với page=… phải đếm bỏ qua các dòng trước).
/// </summary>
public static class ExportEndpoints
{
    public record Cursor(DateTimeOffset Since, string AfterId);
    public record ExportPage<T>(T[] Items, bool HasMore, Cursor? Next);

    public record VideoExport(
        string VideoId, string Url, string? Caption, DateTimeOffset? CreatedAt, int? DurationS,
        string? AuthorId, string? AuthorHandle, string? MusicId, string? MusicTitle, string? Language,
        bool IsAd, bool IsBranded, bool IsPhoto, string UsConfidence, string[] Hashtags,
        DateTimeOffset? StatsAt, long? Plays, long? Likes, long? Comments, long? Shares, long? Saves,
        DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt);

    public record AnalysisExport(
        long Id, string VideoId, string Depth, string Model, string PromptVersion,
        string? HookTypePrimary, string[] HookTypesSecondary, string? HookText, string? HookTemplate, string? HookModality,
        string? Format, string? ShotScale, string? Pov, string? MusicRole, string? Emotion, string? CtaType,
        string? ProductCategory, string? OnScreenText, string? Transcript03s, double? CutsPerSec, double? Confidence,
        DateTimeOffset AnalyzedAt);

    public record SoundExport(
        string MusicId, string? Title, string? AuthorName, bool? IsOriginal, bool? IsCommerceMusic, bool? HasCommerceRight,
        int? DurationS, string? SpotifyId, string? AppleId, DateTimeOffset FirstSeen, DateTimeOffset LastSeen);

    public static void MapExportEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/export").WithTags("Export");

        // Video mới hoặc vừa được thấy lại (số liệu mới) kể từ con trỏ. Mốc = last_seen_at.
        g.MapGet("/videos", async (TrendHubDbContext db, DateTimeOffset? since, string? afterId, int? limit, CancellationToken ct) =>
        {
            var size = Math.Clamp(limit ?? 500, 1, 1000);
            var q = db.Videos.AsNoTracking();
            if (since is { } s)
            {
                var id = afterId ?? "";
                q = q.Where(v => v.LastSeenAt > s || (v.LastSeenAt == s && string.Compare(v.VideoId, id) > 0));
            }
            var rows = await q.OrderBy(v => v.LastSeenAt).ThenBy(v => v.VideoId).Take(size + 1)
                .Select(v => new
                {
                    v,
                    Handle = db.Authors.Where(a => a.Id == v.AuthorId).Select(a => a.UniqueId).FirstOrDefault(),
                    Music = db.Sounds.Where(m => m.MusicId == v.MusicId).Select(m => m.Title).FirstOrDefault(),
                    Tags = v.Hashtags.OrderBy(h => h.Tag).Select(h => h.Tag).ToArray(),
                    Snap = v.Snapshots.OrderByDescending(x => x.ObservedAt).FirstOrDefault(),
                })
                .ToListAsync(ct);

            var items = rows.Take(size).Select(r => new VideoExport(
                r.v.VideoId, r.v.Url, r.v.Caption, r.v.CreatedAtTiktok, r.v.DurationS,
                r.v.AuthorId, r.Handle, r.v.MusicId, r.Music, r.v.Language,
                r.v.IsAd, r.v.IsBranded, r.v.IsPhoto, r.v.UsConfidence.ToString(), r.Tags,
                r.Snap?.ObservedAt, r.Snap?.Plays, r.Snap?.Likes, r.Snap?.Comments, r.Snap?.Shares, r.Snap?.Saves,
                r.v.FirstSeenAt, r.v.LastSeenAt)).ToArray();
            return Page(items, rows.Count > size, v => new Cursor(v.LastSeenAt, v.VideoId));
        })
        .WithSummary("Xuất video tăng dần theo last_seen_at (cho hệ thống khác đồng bộ)");

        // Kết quả phân tích hook (AI). Mỗi lần phân tích lại = 1 dòng mới (id tăng dần) → hệ thống kia lấy dòng mới nhất mỗi video.
        g.MapGet("/analyses", async (TrendHubDbContext db, long? afterId, int? limit, CancellationToken ct) =>
        {
            var size = Math.Clamp(limit ?? 500, 1, 1000);
            var from = afterId ?? 0;
            var rows = await db.VideoAnalyses.AsNoTracking().Where(a => a.Id > from).OrderBy(a => a.Id).Take(size + 1)
                .Select(a => new AnalysisExport(a.Id, a.VideoId, a.Depth.ToString(), a.Model, a.PromptVersion,
                    a.HookTypePrimary, a.HookTypesSecondary, a.HookText, a.HookTemplate, a.HookModality,
                    a.Format, a.ShotScale, a.Pov, a.MusicRole, a.Emotion, a.CtaType,
                    a.ProductCategory, a.OnScreenText, a.Transcript03s, a.CutsPerSec, a.Confidence, a.AnalyzedAt))
                .ToListAsync(ct);
            var items = rows.Take(size).ToArray();
            return Page(items, rows.Count > size, a => new Cursor(a.AnalyzedAt, a.Id.ToString()));
        })
        .WithSummary("Xuất kết quả phân tích hook theo id tăng dần (gửi lại next.afterId)");

        // Nhạc mới hoặc vừa thấy lại trên chart / trong video. Mốc = last_seen.
        g.MapGet("/sounds", async (TrendHubDbContext db, DateTimeOffset? since, string? afterId, int? limit, CancellationToken ct) =>
        {
            var size = Math.Clamp(limit ?? 500, 1, 1000);
            var q = db.Sounds.AsNoTracking();
            if (since is { } s)
            {
                var id = afterId ?? "";
                q = q.Where(m => m.LastSeen > s || (m.LastSeen == s && string.Compare(m.MusicId, id) > 0));
            }
            var rows = await q.OrderBy(m => m.LastSeen).ThenBy(m => m.MusicId).Take(size + 1)
                .Select(m => new SoundExport(m.MusicId, m.Title, m.AuthorName, m.IsOriginal, m.IsCommerceMusic,
                    m.HasCommerceRight, m.DurationS, m.SpotifyId, m.AppleId, m.FirstSeen, m.LastSeen))
                .ToListAsync(ct);
            var items = rows.Take(size).ToArray();
            return Page(items, rows.Count > size, m => new Cursor(m.LastSeen, m.MusicId));
        })
        .WithSummary("Xuất nhạc tăng dần theo last_seen (cho hệ thống khác đồng bộ)");
    }

    /// <summary>
    /// "next" luôn có khi trang có dữ liệu (kể cả trang cuối) → hệ thống kia lưu lại làm điểm bắt đầu lần sau.
    /// Trang rỗng → next = null: giữ nguyên con trỏ cũ.
    /// </summary>
    private static ExportPage<T> Page<T>(T[] items, bool hasMore, Func<T, Cursor> cursor) =>
        new(items, hasMore, items.Length == 0 ? null : cursor(items[^1]));
}
