using System.Globalization;
using System.Text;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using TrendHub.Application.Budget;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Infrastructure.Jobs;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Api.Endpoints;

/// <summary>Nhạc: 150 bài hot mỗi tuần, tra cứu, chi tiết, xuất CSV, nút "Lấy thêm nhạc hot mới".</summary>
public static class SoundEndpoints
{
    public record HotSoundDto(
        int Rank, string MusicId, string? Title, string? Author, double Score, string[] Sources,
        int? BestChartRank, int VideoCount, long VideoPlays, bool IsNew,
        bool? IsCommerceMusic, bool? HasCommerceRight, bool? IsOriginal, string TikTokUrl);
    public record HotSoundList(DateOnly? Week, HotSoundDto[] Items);
    public record SoundDto(string MusicId, string? Title, string? Author, bool? IsOriginal, bool? IsCommerceMusic,
        bool? HasCommerceRight, int? DurationS, DateTimeOffset FirstSeen, DateTimeOffset LastSeen, string TikTokUrl);
    public record ChartPoint(DateTimeOffset ObservedAt, string Chart, int Rank, int? RankChange, bool IsNew);
    public record HotWeek(DateOnly Week, int Rank, double Score);
    public record SoundVideo(string VideoId, string Url, string? Caption, long Plays, double Score);
    public record SoundDetail(SoundDto Sound, ChartPoint[] ChartHistory, HotWeek[] HotWeeks, SoundVideo[] TopVideos);
    public record RefreshAccepted(string JobId, string HotSoundsJobId, decimal EstimateUsd);
    public record Refused(string Reason, DateTimeOffset? NextAllowedAt);
    /// <summary>Kết quả "xem trước" một nút tốn tiền: bấm được không, vì sao, khi nào bấm lại được, ước tính bao nhiêu.</summary>
    public record ActionCheck(bool Allowed, string? Reason, DateTimeOffset? NextAllowedAt, decimal EstimateUsd);

    // Link mở bài trên TikTok: phần chữ trước id không quan trọng, TikTok tự chuyển đúng bài
    private static string TikTokUrl(string musicId) => $"https://www.tiktok.com/music/x-{musicId}";

    public static void MapSoundEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/sounds").WithTags("Sounds");

        g.MapGet("/hot", async (TrendHubDbContext db, DateOnly? week, CancellationToken ct) =>
            await LoadHotAsync(db, week, ct))
        .WithSummary("150 nhạc hot của 1 tuần (mặc định tuần mới nhất), kèm cờ dùng thương mại");

        // File CSV mở bằng Excel/Google Sheets — giao danh sách cho người làm video
        g.MapGet("/hot/export.csv", async (TrendHubDbContext db, DateOnly? week, CancellationToken ct) =>
        {
            var list = await LoadHotAsync(db, week, ct);
            var sb = new StringBuilder();
            sb.AppendLine("rank,music_id,title,author,score,sources,best_chart_rank,video_count,is_new,is_commerce_music,has_commerce_right,tiktok_url");
            // InvariantCulture: máy đặt locale tiếng Việt sẽ in 8,5035 (dấu phẩy thập phân) → vỡ cột CSV.
            // Lỗi thật khi chạy thử 11/12/2026.
            var inv = CultureInfo.InvariantCulture;
            foreach (var s in list.Items)
                sb.AppendLine(string.Join(',', s.Rank, s.MusicId, Csv(s.Title), Csv(s.Author), s.Score.ToString(inv),
                    Csv(string.Join('|', s.Sources)), s.BestChartRank, s.VideoCount, Bool(s.IsNew),
                    Bool(s.IsCommerceMusic), Bool(s.HasCommerceRight), s.TikTokUrl));
            // BOM UTF-8 đầu file: Excel mới hiểu đúng tiếng Việt / ký tự đặc biệt trong tên bài
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", $"hot-sounds-{list.Week:yyyy-MM-dd}.csv");
        })
        .WithSummary("Xuất 150 nhạc hot ra CSV");

        g.MapGet("/", async (TrendHubDbContext db, string? q, int? page, int? pageSize, CancellationToken ct) =>
        {
            var p = Math.Max(1, page ?? 1);
            var size = Math.Clamp(pageSize ?? 50, 1, 200);
            var query = db.Sounds.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q))
            {
                // ILike = tìm không phân biệt hoa thường (Postgres)
                var pattern = $"%{q.Trim()}%";
                query = query.Where(s => EF.Functions.ILike(s.Title ?? "", pattern) || EF.Functions.ILike(s.AuthorName ?? "", pattern)
                                         || s.MusicId == q.Trim());
            }
            return await query.OrderByDescending(s => s.LastSeen).Skip((p - 1) * size).Take(size)
                .Select(s => ToDto(s)).ToListAsync(ct);
        })
        .WithSummary("Tìm nhạc theo tên bài / tác giả / music_id");

        g.MapGet("/{id}", async (string id, TrendHubDbContext db, CancellationToken ct) =>
        {
            var s = await db.Sounds.FirstOrDefaultAsync(x => x.MusicId == id, ct);
            if (s is null) return Results.NotFound();
            var chart = await db.SoundChartEntries.Where(e => e.MusicId == id).OrderBy(e => e.ObservedAt)
                .Select(e => new ChartPoint(e.ObservedAt, e.Chart.ToString(), e.Rank, e.RankChange, e.IsNew)).ToArrayAsync(ct);
            var hot = await db.WeeklyHotSounds.Where(h => h.MusicId == id).OrderBy(h => h.Week)
                .Select(h => new HotWeek(h.Week, h.Rank, h.SoundScore)).ToArrayAsync(ct);
            // Video dùng bài, điểm cao nhất trước (lấy điểm của tuần mới nhất mỗi video)
            var videos = await (from v in db.Videos
                                where v.MusicId == id
                                let sc = db.VideoScores.Where(x => x.VideoId == v.VideoId).OrderByDescending(x => x.Week).FirstOrDefault()
                                orderby sc == null ? double.MinValue : sc.Score descending
                                select new SoundVideo(v.VideoId, v.Url, v.Caption, sc == null ? 0 : sc.Plays, sc == null ? 0 : sc.Score))
                               .Take(20).ToArrayAsync(ct);
            return Results.Ok(new SoundDetail(ToDto(s), chart, hot, videos));
        })
        .Produces<SoundDetail>()
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Chi tiết 1 bài: lịch sử hạng chart, các tuần lọt top hot, video dùng bài");

        // ---- Nút "Lấy thêm nhạc hot mới" ----
        // Kiểm tra ngân sách NGAY TẠI ĐÂY để trả lời người bấm liền (409 + lý do), không đợi job chạy mới biết.
        // Job vẫn tự kiểm tra lại lần nữa khi chạy (phòng 2 request chen nhau).
        // Xem trước (KHÔNG chạy gì, không tốn tiền): frontend gọi khi mở trang để khóa nút + hiện "Chờ đến HH:mm"
        // và chi phí ước tính TRƯỚC khi người dùng bấm.
        g.MapGet("/refresh", async (IBudgetGuard budget, ISoundChartSource source, JobStorage storage, CancellationToken ct) =>
            await CheckRefreshAsync(budget, source, storage, ct))
        .WithSummary("Nút \"Lấy thêm nhạc hot mới\" bấm được không, chi phí ước tính bao nhiêu (không chạy gì)");

        g.MapPost("/refresh", async (IBudgetGuard budget, ISoundChartSource source, IBackgroundJobClient jobs,
            JobStorage storage, CancellationToken ct) =>
        {
            var check = await CheckRefreshAsync(budget, source, storage, ct);
            if (!check.Allowed)
                return Results.Conflict(new Refused(check.Reason ?? "Không đủ ngân sách", check.NextAllowedAt));
            var estimate = check.EstimateUsd;

            var id = jobs.Enqueue<SoundChartJob>(j => j.RunAsync(IngestTrigger.Manual, true, "api", CancellationToken.None));
            // Có bài mới → tính lại 150 bài hot của tuần hiện tại
            var hotId = jobs.ContinueJobWith<WeeklyHotSoundJob>(id, j => j.RunAsync(null, CancellationToken.None));
            // Bài mới có ảnh bìa với link sẽ hết hạn → chép luôn (miễn phí)
            jobs.ContinueJobWith<CoverCopyJob>(id, j => j.RunAsync(CancellationToken.None), JobContinuationOptions.OnAnyFinishedState);
            return Results.Accepted($"/api/jobs/{id}", new RefreshAccepted(id, hotId, estimate));
        })
        .Produces<RefreshAccepted>(StatusCodes.Status202Accepted)
        .Produces<Refused>(StatusCodes.Status409Conflict)
        .WithSummary("Lấy thêm nhạc hot MỚI (chỉ bài chưa có). 409 nếu đang chờ 6h hoặc hết ngân sách nút bấm");
    }

    /// <summary>
    /// Kiểm tra dùng chung cho GET (xem trước) và POST (bấm thật).
    /// Kiểm tra ngân sách NGAY TẠI API để trả lời người bấm liền (409 + lý do), không đợi job chạy mới biết.
    /// Job vẫn tự kiểm tra lại lần nữa khi chạy (phòng 2 request chen nhau).
    /// </summary>
    private static async Task<ActionCheck> CheckRefreshAsync(IBudgetGuard budget, ISoundChartSource source, JobStorage storage,
        CancellationToken ct)
    {
        var estimate = source.EstimateCostUsd(onlyNew: true);
        if (HangfireJobs.IsPending<SoundChartJob>(storage, args => args.Length > 0 && Equals(args[0], IngestTrigger.Manual)))
            return new ActionCheck(false, "Đang có một lần lấy nhạc chưa xong", null, estimate);
        var decision = await budget.CheckAsync(BudgetBucket.ManualSounds, source.Actor, estimate, ct);
        return new ActionCheck(decision.Allowed, decision.Reason, decision.NextAllowedAt, estimate);
    }

    private static async Task<HotSoundList> LoadHotAsync(TrendHubDbContext db, DateOnly? week, CancellationToken ct)
    {
        var w = await ApiWeek.ResolveHotAsync(db, week, ct);
        if (w is null) return new HotSoundList(null, []);
        var rows = await (from h in db.WeeklyHotSounds
                          where h.Week == w
                          join s in db.Sounds on h.MusicId equals s.MusicId into sj
                          from s in sj.DefaultIfEmpty()
                          orderby h.Rank
                          select new { h, s }).ToListAsync(ct);
        return new HotSoundList(w, rows.Select(r => new HotSoundDto(
            r.h.Rank, r.h.MusicId, r.s?.Title, r.s?.AuthorName, r.h.SoundScore, r.h.Sources, r.h.BestChartRank,
            r.h.UsVideoCount, r.h.VideoPlays, r.h.IsNew, r.s?.IsCommerceMusic, r.s?.HasCommerceRight, r.s?.IsOriginal,
            TikTokUrl(r.h.MusicId))).ToArray());
    }

    private static SoundDto ToDto(TrendHub.Domain.Core.Sound s) => new(s.MusicId, s.Title, s.AuthorName, s.IsOriginal,
        s.IsCommerceMusic, s.HasCommerceRight, s.DurationS, s.FirstSeen, s.LastSeen, TikTokUrl(s.MusicId));

    /// <summary>true/false chữ thường; null → ô trống (chưa biết).</summary>
    private static string Bool(bool? b) => b is null ? "" : b.Value ? "true" : "false";

    /// <summary>Bọc ô CSV trong "..." và nhân đôi dấu " bên trong (chuẩn RFC 4180) → tên bài có dấu phẩy vẫn đúng cột.</summary>
    private static string Csv(string? s) => s is null ? "" : $"\"{s.Replace("\"", "\"\"")}\"";
}
