using Microsoft.EntityFrameworkCore;
using TrendHub.Application.Analysis;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Infrastructure.Persistence;

// Endpoint: GET /api/videos (lọc + sắp xếp + phân trang), /api/videos/{id}, /api/videos/heatmap.
// Đọc: analytics.video_score_weekly (gốc), core.video/author/sound/video_hashtag/video_snapshot/video_source/seed/media_asset,
//      analytics.video_media_feature, video_analysis, video_label. Không ghi gì.
// Web: routes/videos/index.tsx (danh sách), videos/$id.tsx (chi tiết), hashtags.tsx (heatmap), sounds/$id.tsx.
namespace TrendHub.Api.Endpoints;

/// <summary>Tra cứu video đã chấm điểm. Mọi số liệu lấy từ analytics.video_score_weekly của 1 tuần.</summary>
public static class VideoEndpoints
{
    public record VideoItem(
        string VideoId, string Url, string? Caption, DateTimeOffset? CreatedAt, int? DurationS,
        string? AuthorHandle, string? MusicId, string? MusicTitle,
        long Plays, long Likes, long Comments, long Shares, long Saves,
        double Velocity, double Engagement, double Score, int? Rank,
        bool IsAd, bool IsBranded, bool IsPhoto, string? CoverUrl, string[] Hashtags);
    public record VideoPage(DateOnly? Week, int Total, int Page, int PageSize, VideoItem[] Items);
    public record SnapshotDto(DateTimeOffset ObservedAt, long? Plays, long? Likes, long? Comments, long? Shares, long? Saves);
    public record SourceDto(DateTimeOffset ObservedAt, string? Channel, string? Seed, long RunId);
    public record ScoreDto(DateOnly Week, double Score, int? Rank, double Velocity, double Engagement);
    /// <summary>Day: 0 = thứ 2 … 6 = Chủ nhật; Hour: 0–23 giờ New York.</summary>
    public record HeatCell(int Day, int Hour, int Videos, double AvgScore);
    public record Heatmap(DateOnly? Week, HeatCell[] Cells);
    /// <summary>Đặc trưng đo bằng ffmpeg + Whisper (Bước 7). FrameCount khung → /api/media/frames/{id}/{0..n-1}.</summary>
    public record MediaDto(
        bool HasMp4, double? DurationS, int CutCount, double? CutsPerSec, string? Pacing, bool HasAudio,
        string? Transcript, string? Transcript03s, double? SpeechRatio, int FrameCount, DateTimeOffset ExtractedAt);
    /// <summary>Kết quả AI (bản mới nhất của prompt hiện tại; ưu tiên phân tích sâu).</summary>
    public record AnalysisDto(
        string Depth, string Model, string PromptVersion, string? HookTypePrimary, string[] HookTypesSecondary,
        string? HookText, string? HookTemplate, string? HookModality, string? Format, string? ShotScale, string? Pov,
        string? MusicRole, string? Emotion, string? CtaType, string? ProductCategory, string? OnScreenText,
        double? Confidence, DateTimeOffset AnalyzedAt);
    public record VideoDetail(
        VideoItem Video, SnapshotDto[] Snapshots, SourceDto[] FoundBy, ScoreDto[] Scores,
        MediaDto? Media, AnalysisDto? Analysis, AnalysisEndpoints.LabelDto? Label);

    public static void MapVideoEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/videos").WithTags("Videos");

        // Ví dụ: /api/videos?hashtag=lunchinmycity&minScore=1&sort=score&page=1&pageSize=20
        // hookType / format: nhãn AI (prompt hiện tại); pacing: Slow | Medium | Fast (đo bằng ffmpeg)
        g.MapGet("/", async (TrendHubDbContext db, DateOnly? week, string? hashtag, string? musicId, double? minScore,
            bool? includeAds, bool? includePhotos, string? hookType, string? format, string? pacing,
            string? sort, int? page, int? pageSize, CancellationToken ct) =>
        {
            var w = await ApiWeek.ResolveAsync(db, week, ct);
            var p = Math.Max(1, page ?? 1);
            var size = Math.Clamp(pageSize ?? 20, 1, 100);
            if (w is null) return new VideoPage(null, 0, p, size, []);

            // Truy vấn gốc: điểm của tuần nối video. Các bộ lọc dưới đây chỉ THÊM điều kiện WHERE (EF dịch thành 1 câu SQL)
            var q = from s in db.VideoScores
                    join v in db.Videos on s.VideoId equals v.VideoId
                    where s.Week == w
                    select new { s, v };
            // Mặc định ẩn quảng cáo + nội dung thương hiệu (người làm video muốn xem trend TỰ NHIÊN)
            if (includeAds != true) q = q.Where(x => x.s.Eligible);
            if (includePhotos == false) q = q.Where(x => !x.v.IsPhoto);
            if (!string.IsNullOrWhiteSpace(hashtag))
            {
                var tag = BrandedContent.NormalizeTag(hashtag);
                q = q.Where(x => db.VideoHashtags.Any(h => h.VideoId == x.v.VideoId && h.Tag == tag));
            }
            if (!string.IsNullOrWhiteSpace(musicId)) q = q.Where(x => x.v.MusicId == musicId);
            if (minScore is { } ms) q = q.Where(x => x.s.Score >= ms);
            var version = HookTaxonomy.PromptVersion;
            if (!string.IsNullOrWhiteSpace(hookType))
                q = q.Where(x => db.VideoAnalyses.Any(a => a.VideoId == x.v.VideoId && a.PromptVersion == version && a.HookTypePrimary == hookType));
            if (!string.IsNullOrWhiteSpace(format))
                q = q.Where(x => db.VideoAnalyses.Any(a => a.VideoId == x.v.VideoId && a.PromptVersion == version && a.Format == format));
            // Nhận chuỗi "Fast"/"Medium"/"Slow" (không khai kiểu enum: OpenAPI sẽ mô tả enum là SỐ → link lọc khó đọc)
            if (Enum.TryParse<Pacing>(pacing, ignoreCase: true, out var pc))
                q = q.Where(x => db.VideoMediaFeatures.Any(f => f.VideoId == x.v.VideoId && f.Pacing == pc));

            q = sort switch
            {
                "plays" => q.OrderByDescending(x => x.s.Plays),
                "velocity" => q.OrderByDescending(x => x.s.Velocity),
                "engagement" => q.OrderByDescending(x => x.s.Engagement),
                "recent" => q.OrderByDescending(x => x.v.CreatedAtTiktok),
                _ => q.OrderByDescending(x => x.s.Score),
            };

            // Đếm tổng (để web vẽ phân trang) rồi lấy đúng 1 trang; tên creator/nhạc/hashtag lấy bằng subquery trong cùng câu SQL
            var total = await q.CountAsync(ct);
            var rows = await q.Skip((p - 1) * size).Take(size)
                .Select(x => new
                {
                    x.s, x.v,
                    Handle = db.Authors.Where(a => a.Id == x.v.AuthorId).Select(a => a.UniqueId).FirstOrDefault(),
                    Music = db.Sounds.Where(m => m.MusicId == x.v.MusicId).Select(m => m.Title).FirstOrDefault(),
                    Tags = db.VideoHashtags.Where(h => h.VideoId == x.v.VideoId).Select(h => h.Tag).ToArray(),
                })
                .ToListAsync(ct);

            return new VideoPage(w, total, p, size, rows.Select(r => ToItem(r.s, r.v, r.Handle, r.Music, r.Tags)).ToArray());
        })
        .WithSummary("Video đã chấm điểm của 1 tuần (mặc định tuần mới nhất), lọc theo hashtag / nhạc / điểm / hook / format / nhịp");

        g.MapGet("/{id}", async (string id, TrendHubDbContext db, CancellationToken ct) =>
        {
            var v = await db.Videos.FirstOrDefaultAsync(x => x.VideoId == id, ct);
            if (v is null) return Results.NotFound();
            var latest = await db.VideoScores.Where(s => s.VideoId == id).OrderByDescending(s => s.Week).FirstOrDefaultAsync(ct);   // điểm tuần gần nhất
            var handle = await db.Authors.Where(a => a.Id == v.AuthorId).Select(a => a.UniqueId).FirstOrDefaultAsync(ct);
            var music = await db.Sounds.Where(m => m.MusicId == v.MusicId).Select(m => m.Title).FirstOrDefaultAsync(ct);
            var tags = await db.VideoHashtags.Where(h => h.VideoId == id).Select(h => h.Tag).ToArrayAsync(ct);

            var snaps = await db.VideoSnapshots.Where(s => s.VideoId == id).OrderBy(s => s.ObservedAt)
                .Select(s => new SnapshotDto(s.ObservedAt, s.Plays, s.Likes, s.Comments, s.Shares, s.Saves)).ToArrayAsync(ct);
            // "Tìm thấy nhờ đâu": kênh + seed (provenance)
            var found = await (from vs in db.VideoSources
                               where vs.VideoId == id
                               join sd in db.Seeds on vs.SeedId equals sd.Id into sj
                               from sd in sj.DefaultIfEmpty()
                               orderby vs.ObservedAt
                               select new SourceDto(vs.ObservedAt, vs.Channel.ToString(), sd == null ? null : sd.Value, vs.RunId))
                              .ToArrayAsync(ct);
            var scores = await db.VideoScores.Where(s => s.VideoId == id).OrderBy(s => s.Week)
                .Select(s => new ScoreDto(s.Week, s.Score, s.Rank, s.Velocity, s.Engagement)).ToArrayAsync(ct);

            var hasMp4 = await db.MediaAssets.AnyAsync(a => a.VideoId == id && a.Kind == MediaKind.Mp4, ct);
            var media = await db.VideoMediaFeatures.Where(f => f.VideoId == id)
                .Select(f => new MediaDto(hasMp4, f.DurationS, f.CutCount, f.CutsPerSec, f.Pacing == null ? null : f.Pacing.ToString(),
                    f.HasAudio, f.Transcript, f.Transcript03s, f.SpeechRatio, f.FrameKeys.Length, f.ExtractedAt))
                .FirstOrDefaultAsync(ct);
            var version = HookTaxonomy.PromptVersion;
            var a = await db.VideoAnalyses.Where(x => x.VideoId == id && x.PromptVersion == version)
                .OrderByDescending(x => x.Depth == AnalysisDepth.Full).ThenByDescending(x => x.AnalyzedAt).FirstOrDefaultAsync(ct);
            var label = await db.VideoLabels.Where(l => l.VideoId == id)
                .Select(l => new AnalysisEndpoints.LabelDto(l.HookTypePrimary, l.Format, l.Note, l.LabeledAt)).FirstOrDefaultAsync(ct);

            return Results.Ok(new VideoDetail(ToItem(latest, v, handle, music, tags), snaps, found, scores, media,
                a is null ? null : new AnalysisDto(a.Depth.ToString(), a.Model, a.PromptVersion, a.HookTypePrimary, a.HookTypesSecondary,
                    a.HookText, a.HookTemplate, a.HookModality, a.Format, a.ShotScale, a.Pov, a.MusicRole, a.Emotion, a.CtaType,
                    a.ProductCategory, a.OnScreenText, a.Confidence, a.AnalyzedAt),
                label));
        })
        .Produces<VideoDetail>()
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Chi tiết 1 video: số liệu theo thời gian, tìm thấy nhờ seed/kênh nào, điểm từng tuần, phân tích media/hook, nhãn tay");

        // Heatmap "đăng lúc nào thì lên": thứ × giờ (giờ New York) của video trong tuần, đếm + điểm trung bình.
        // Chỉ video sạch (eligible). Không cần phân tích hook → làm được ngay từ dữ liệu Bước 4–5.
        g.MapGet("/heatmap", async (TrendHubDbContext db, DateOnly? week, CancellationToken ct) =>
        {
            var w = await ApiWeek.ResolveAsync(db, week, ct);
            if (w is null) return new Heatmap(null, []);
            var rows = await (from s in db.VideoScores
                              join v in db.Videos on s.VideoId equals v.VideoId
                              where s.Week == w && s.Eligible && v.CreatedAtTiktok != null
                              select new { v.CreatedAtTiktok, s.Score }).ToListAsync(ct);
            var ny = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
            var cells = rows
                .Select(r => (Local: TimeZoneInfo.ConvertTime(r.CreatedAtTiktok!.Value, ny), r.Score))
                // Thứ 2 = 0 … Chủ nhật = 6 (DayOfWeek của .NET bắt đầu từ Chủ nhật = 0)
                .GroupBy(x => (Day: ((int)x.Local.DayOfWeek + 6) % 7, x.Local.Hour))
                .Select(g => new HeatCell(g.Key.Day, g.Key.Hour, g.Count(), Math.Round(g.Average(x => x.Score), 3)))
                .OrderBy(c => c.Day).ThenBy(c => c.Hour).ToArray();
            return new Heatmap(w, cells);
        })
        .WithSummary("Video của tuần theo thứ × giờ đăng (giờ New York): số video + điểm trung bình");
    }

    /// <summary>Gộp video + điểm tuần thành 1 dòng trả về. Chưa có điểm (s = null) → số liệu 0.</summary>
    private static VideoItem ToItem(TrendHub.Domain.Analytics.VideoScoreWeekly? s, TrendHub.Domain.Core.Video v,
        string? handle, string? musicTitle, string[] tags) => new(
        v.VideoId, v.Url, v.Caption, v.CreatedAtTiktok, v.DurationS, handle, v.MusicId, musicTitle,
        s?.Plays ?? 0, s?.Likes ?? 0, s?.Comments ?? 0, s?.Shares ?? 0, s?.Saves ?? 0,
        Math.Round(s?.Velocity ?? 0, 2), Math.Round(s?.Engagement ?? 0, 4), Math.Round(s?.Score ?? 0, 3), s?.Rank,
        v.IsAd, v.IsBranded, v.IsPhoto, v.CoverUrl, tags);
}
