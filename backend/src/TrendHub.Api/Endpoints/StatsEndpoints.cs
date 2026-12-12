using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TrendHub.Application.Budget;
using TrendHub.Domain;
using TrendHub.Infrastructure.Jobs;
using TrendHub.Infrastructure.Persistence;

// Endpoint: GET /api/stats/overview (trang Tổng quan + thanh ngân sách), GET /api/runs (trang Lịch sử chạy),
//           POST /api/analytics/recompute (tính lại điểm miễn phí). Đọc gần như mọi bảng chính; chỉ ghi qua job.
namespace TrendHub.Api.Endpoints;

/// <summary>Tổng quan kho + lịch sử các lần chạy Apify (trang chủ dashboard ở Bước 6).</summary>
public static class StatsEndpoints
{
    public record LastRun(string Actor, DateTimeOffset StartedAt, string Status, int Items, decimal CostUsd);
    public record SpendInfo(decimal MonthUsd, decimal CapUsd, decimal PlanUsd);
    public record Ratios(double Photo, double Ad, double Branded);
    public record Overview(
        int Videos, int Sounds, int Authors, Dictionary<string, int> ActiveSeedsBySource,
        DateOnly? LatestWeek, int VideosLatestWeek, int HotSoundsLatestWeek,
        SpendInfo ApifySpend, Ratios Ratios, LastRun[] LastRuns, WeekStat[] Weeks);
    /// <summary>1 điểm trên biểu đồ "video / tuần": video đã chấm, video sạch, số nhạc hot.</summary>
    public record WeekStat(DateOnly Week, int Videos, int Eligible, int HotSounds);
    public record Recompute(DateOnly? Week, string ScoreJobId, string HotSoundsJobId, string SnowballJobId);
    public record RunDto(long Id, string Actor, string Trigger, string Status, DateTimeOffset StartedAt,
        DateTimeOffset? FinishedAt, int Items, decimal CostUsd, string? Error, string? RequestedBy, string? ApifyRunId);

    public static void MapStatsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api").WithTags("Stats");

        g.MapGet("/stats/overview", async (TrendHubDbContext db, IOptions<ApifyBudgetOptions> budget, TimeProvider clock,
            CancellationToken ct) =>
        {
            var now = clock.GetUtcNow();
            var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);

            var videos = await db.Videos.CountAsync(ct);
            var week = await ApiWeek.ResolveAsync(db, null, ct);
            var seeds = await db.Seeds.Where(s => s.IsActive).GroupBy(s => s.Source)
                .Select(x => new { x.Key, N = x.Count() }).ToListAsync(ct);
            // Chi phí tháng = tổng cost_usd của raw.ingest_run (cùng cách BudgetGuard tính)
            var spent = await db.IngestRuns.Where(r => r.StartedAt >= monthStart).SumAsync(r => (decimal?)r.CostUsd, ct) ?? 0m;
            // Lần chạy gần nhất của MỖI actor
            var last = await db.IngestRuns.GroupBy(r => r.Actor)
                .Select(x => x.OrderByDescending(r => r.StartedAt).First()).ToListAsync(ct);

            // 26 tuần gần nhất cho biểu đồ đường (tuần chưa có nhạc hot → 0)
            var weekly = await db.VideoScores.GroupBy(s => s.Week)
                .Select(x => new { Week = x.Key, N = x.Count(), E = x.Count(s => s.Eligible) })
                .OrderByDescending(x => x.Week).Take(26).ToListAsync(ct);
            var hotByWeek = await db.WeeklyHotSounds.GroupBy(h => h.Week)
                .Select(x => new { Week = x.Key, N = x.Count() }).ToDictionaryAsync(x => x.Week, x => x.N, ct);

            // Tỉ lệ trên tổng video trong kho (vd 0,12 = 12% là bài ảnh)
            double Ratio(int n) => videos == 0 ? 0 : Math.Round((double)n / videos, 4);
            return new Overview(
                videos,
                await db.Sounds.CountAsync(ct),
                await db.Authors.CountAsync(ct),
                seeds.ToDictionary(x => x.Key.ToString(), x => x.N),
                week,
                week is null ? 0 : await db.VideoScores.CountAsync(s => s.Week == week, ct),
                week is null ? 0 : await db.WeeklyHotSounds.CountAsync(s => s.Week == week, ct),
                new SpendInfo(spent, budget.Value.MonthlyUsd, 5m),
                new Ratios(Ratio(await db.Videos.CountAsync(v => v.IsPhoto, ct)),
                           Ratio(await db.Videos.CountAsync(v => v.IsAd, ct)),
                           Ratio(await db.Videos.CountAsync(v => v.IsBranded, ct))),
                last.Select(r => new LastRun(r.Actor ?? r.Source, r.StartedAt, r.Status.ToString(), r.ItemCount, r.CostUsd))
                    .OrderByDescending(r => r.StartedAt).ToArray(),
                weekly.OrderBy(x => x.Week)
                    .Select(x => new WeekStat(x.Week, x.N, x.E, hotByWeek.GetValueOrDefault(x.Week))).ToArray());
        })
        .WithSummary("Tổng quan: số video/nhạc/seed, tuần mới nhất, chi phí Apify tháng này / $5, tỉ lệ ảnh/quảng cáo");

        g.MapGet("/runs", async (TrendHubDbContext db, int? limit, CancellationToken ct) =>
            await db.IngestRuns.OrderByDescending(r => r.Id).Take(Math.Clamp(limit ?? 50, 1, 500))
                .Select(r => new RunDto(r.Id, r.Actor ?? r.Source, r.Trigger.ToString(), r.Status.ToString(), r.StartedAt,
                    r.FinishedAt, r.ItemCount, r.CostUsd, r.Error, r.RequestedBy, r.ApifyRunId))
                .ToListAsync(ct))
        .WithSummary("Lịch sử các lần chạy Apify (mới nhất trước)");

        // Tính lại điểm → nhạc hot + snowball từ dữ liệu ĐÃ CÓ (không gọi Apify, không tốn tiền).
        // Dùng khi đổi công thức điểm, hoặc muốn xem kết quả mà không chạy cả chuỗi hằng tuần.
        g.MapPost("/analytics/recompute", (DateOnly? week, IBackgroundJobClient jobs) =>
        {
            var score = jobs.Enqueue<ScoreJob>(j => j.RunAsync(week, CancellationToken.None));
            // 2 job sau chạy song song, cả 2 đều chờ ScoreJob xong
            var hot = jobs.ContinueJobWith<WeeklyHotSoundJob>(score, j => j.RunAsync(week, CancellationToken.None));
            var seeds = jobs.ContinueJobWith<SeedRefreshJob>(score, j => j.RunAsync(week, CancellationToken.None));
            return Results.Accepted($"/api/jobs/{score}", new Recompute(week, score, hot, seeds));
        })
        .Produces<Recompute>(StatusCodes.Status202Accepted)
        .WithSummary("Tính lại điểm video, 150 nhạc hot, seed snowball của 1 tuần (mặc định tuần hiện tại) — miễn phí");
    }
}
