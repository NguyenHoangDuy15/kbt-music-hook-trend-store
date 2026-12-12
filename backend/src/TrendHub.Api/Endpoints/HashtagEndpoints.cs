using Microsoft.EntityFrameworkCore;
using TrendHub.Application.Analytics;
using TrendHub.Infrastructure.Persistence;

// Endpoint: GET /api/hashtags/top?week=&limit=. Đọc: analytics.video_score_weekly, core.video_hashtag, core.seed.
// Web: routes/hashtags.tsx (bảng hashtag + nút "tìm video theo hashtag").
namespace TrendHub.Api.Endpoints;

/// <summary>Hashtag nổi bật trong kho theo tuần (tính trực tiếp, không cần bảng riêng).</summary>
public static class HashtagEndpoints
{
    public record HashtagStat(string Tag, int Videos, int TopVideos, double AvgScore, long TotalPlays, bool IsSeed);
    public record HashtagTop(DateOnly? Week, HashtagStat[] Items);

    public static void MapHashtagEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/hashtags/top", async (TrendHubDbContext db, DateOnly? week, int? limit, CancellationToken ct) =>
        {
            var w = await ApiWeek.ResolveAsync(db, week, ct);
            if (w is null) return new HashtagTop(null, []);
            // "Top video" = 10% video xếp hạng cao nhất tuần — cùng định nghĩa với snowball
            var ranked = await db.VideoScores.CountAsync(s => s.Week == w && s.Rank != null, ct);
            var topCut = Math.Max(1, (int)Math.Ceiling(ranked * 0.1));

            var rows = await (from s in db.VideoScores
                              where s.Week == w && s.Eligible
                              join h in db.VideoHashtags on s.VideoId equals h.VideoId
                              group s by h.Tag into g
                              select new
                              {
                                  Tag = g.Key, Videos = g.Count(), Top = g.Count(x => x.Rank <= topCut),
                                  Avg = g.Average(x => x.Score), Plays = g.Sum(x => x.Plays),
                              })
                             .Where(x => x.Videos >= 2)   // tag chỉ 1 video thì chưa phải "xu hướng"
                             .OrderByDescending(x => x.Top).ThenByDescending(x => x.Videos)
                             .Take(Math.Clamp(limit ?? 50, 1, 500)).ToListAsync(ct);
            var seeds = await db.Seeds.Where(s => s.IsActive).Select(s => s.Value).ToListAsync(ct);
            var seedSet = seeds.ToHashSet();
            return new HashtagTop(w, rows
                .Where(r => !Snowball.GenericTags.Contains(r.Tag))   // bỏ tag chung chung (fyp, viral...) không nói lên chủ đề
                .Select(r => new HashtagStat(r.Tag, r.Videos, r.Top, Math.Round(r.Avg, 3), r.Plays, seedSet.Contains(r.Tag)))
                .ToArray());
        })
        .WithTags("Hashtags")
        .WithSummary("Hashtag nổi bật của tuần: số video, số video trong top 10%, điểm trung bình, đã là seed chưa");
    }
}
