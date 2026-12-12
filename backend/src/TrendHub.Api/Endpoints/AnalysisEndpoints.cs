using Hangfire;
using Microsoft.EntityFrameworkCore;
using TrendHub.Application.Analysis;
using TrendHub.Application.Media;
using TrendHub.Domain;
using TrendHub.Domain.Analytics;
using TrendHub.Infrastructure.Jobs;
using TrendHub.Infrastructure.Persistence;

// Endpoint: GET /api/analysis/status, /taxonomy, /accuracy; POST /api/analysis/run, /classify?limit=;
//           PUT|DELETE /api/videos/{id}/label; GET /api/media/frames/{videoId}/{n}.
// Đọc: core.media_asset, analytics.video_media_feature, video_analysis, video_label. Ghi: analytics.video_label (nhãn tay).
// Web: components/analysis.tsx (AnalysisSection, HookPanel) trên trang /runs và /videos/$id.
namespace TrendHub.Api.Endpoints;

/// <summary>
/// Bước 7: trạng thái phân tích video, chạy tay chuỗi tải → cắt → phân loại, bộ nhãn, nhãn tay, đo độ chính xác.
/// </summary>
public static class AnalysisEndpoints
{
    public record PacingCount(string Pacing, int Videos);
    public record AnalysisStatus(
        string Analyzer, string Model, bool AnalyzerReady, string? NotReadyReason, string PromptVersion,
        int Mp4Files, long Mp4Bytes, int Prepared, int WithSpeech, PacingCount[] Pacing,
        int Analyzed, int Labeled, int PendingFull, decimal EstimatedUsdPerVideo);
    public record ClassifyEnqueued(string JobId, int Videos, decimal EstimateUsd);
    public record ClassifyRefused(string Reason);
    public record AnalysisEnqueued(string DownloadJobId, string PrepareJobId, string AnalyzeJobId);
    public record TaxonomyLabel(string Slug, string Group, string Vi, string Definition);
    public record Taxonomy(string PromptVersion, TaxonomyLabel[] Hooks, TaxonomyLabel[] Formats, string SystemPrompt, string JsonSchema);
    public record AccuracyResult(string PromptVersion, string? Model, AccuracyReport Report);
    public record LabelInput(string? HookTypePrimary, string? Format, string? Note);
    public record LabelDto(string? HookTypePrimary, string? Format, string? Note, DateTimeOffset LabeledAt);

    public static void MapAnalysisEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/analysis").WithTags("Analysis");

        g.MapGet("/status", async (TrendHubDbContext db, IHookAnalyzer analyzer, CancellationToken ct) =>
        {
            var version = HookTaxonomy.PromptVersion;
            // GroupBy(_ => 1): gom cả bảng thành 1 nhóm để lấy COUNT + SUM trong cùng 1 câu SQL
            var mp4 = await db.MediaAssets.Where(a => a.Kind == MediaKind.Mp4)
                .GroupBy(_ => 1).Select(x => new { Count = x.Count(), Bytes = x.Sum(a => a.Bytes) }).FirstOrDefaultAsync(ct);
            var pacing = await db.VideoMediaFeatures.Where(f => f.Pacing != null).GroupBy(f => f.Pacing)
                .Select(x => new { x.Key, Count = x.Count() }).ToListAsync(ct);
            return new AnalysisStatus(
                analyzer.Name, analyzer.Model, analyzer.IsReady, analyzer.NotReadyReason, version,
                mp4?.Count ?? 0, mp4?.Bytes ?? 0,
                await db.VideoMediaFeatures.CountAsync(ct),
                await db.VideoMediaFeatures.CountAsync(f => f.Transcript != null, ct),
                pacing.OrderBy(p => p.Key).Select(p => new PacingCount(p.Key!.Value.ToString(), p.Count)).ToArray(),
                await db.VideoAnalyses.CountAsync(a => a.PromptVersion == version, ct),
                await db.VideoLabels.CountAsync(ct),
                await PendingFullAsync(db, ct),
                analyzer.EstimatedUsdPerVideo);
        })
        .WithSummary("Phân tích video tới đâu: MP4 đã tải, đã cắt/nghe, nhịp, đã phân loại, đã gắn nhãn tay, AI đang cắm");

        // Miễn phí khi chưa cắm AI. Khi đã cắm AI trả phí, bước cuối tốn tiền theo số video (trần AnalyzeMaxPerRun).
        g.MapPost("/run", (IBackgroundJobClient jobs) =>
        {
            var ids = AnalysisChain.Enqueue(jobs, after: null);
            return Results.Accepted($"/api/jobs/{ids.Analyze}", new AnalysisEnqueued(ids.Download, ids.Prepare, ids.Analyze));
        })
        .Produces<AnalysisEnqueued>(StatusCodes.Status202Accepted)
        .WithSummary("Chạy tay: tải MP4 top 10% → ffmpeg + Whisper → AI phân loại (nếu đã cắm)");

        // TỐN TIỀN khi đã cắm AI trả phí: chỉ phân loại tối đa `limit` video đã có khung hình (chạy thử từng ít một).
        g.MapPost("/classify", async (int? limit, IHookAnalyzer analyzer, TrendHubDbContext db, IBackgroundJobClient jobs, CancellationToken ct) =>
        {
            if (!analyzer.IsReady)
                return Results.Conflict(new ClassifyRefused($"Chưa gắn AI: {analyzer.NotReadyReason ?? "Analysis:Analyzer = \"none\""}."));
            // Số video thật sự chạy = min(limit, số đang chờ) → ước tính tiền trả về đúng với việc sẽ làm
            var n = Math.Min(Math.Clamp(limit ?? 5, 1, 300), await PendingFullAsync(db, ct));
            if (n == 0) return Results.Conflict(new ClassifyRefused("Không còn video nào chờ phân loại (đã phân loại hết video có khung hình)."));
            var id = jobs.Enqueue<HookAnalyzeJob>(j => j.RunLimitedAsync(n, CancellationToken.None));
            return Results.Accepted($"/api/jobs/{id}", new ClassifyEnqueued(id, n, n * analyzer.EstimatedUsdPerVideo));
        })
        .Produces<ClassifyEnqueued>(StatusCodes.Status202Accepted)
        .Produces<ClassifyRefused>(StatusCodes.Status409Conflict)
        .WithSummary("Chạy AI phân loại hook cho tối đa N video đã có khung hình (tốn tiền nếu AI trả phí)");

        g.MapGet("/taxonomy", () => new Taxonomy(
            HookTaxonomy.PromptVersion,
            HookTaxonomy.Hooks.Select(ToDto).ToArray(),
            HookTaxonomy.Formats.Select(ToDto).ToArray(),
            HookPrompt.System,
            HookPrompt.JsonSchema))
        .WithSummary("Bộ nhãn hook/format + lời dặn và khuôn JSON dùng chung cho mọi AI");

        // So nhãn người gắn với nhãn AI (cùng prompt version). Ưu tiên kết quả phân tích sâu nếu có cả hai.
        g.MapGet("/accuracy", async (TrendHubDbContext db, string? promptVersion, CancellationToken ct) =>
        {
            var version = promptVersion ?? HookTaxonomy.PromptVersion;
            var rows = await (from l in db.VideoLabels
                              join a in db.VideoAnalyses on l.VideoId equals a.VideoId
                              where a.PromptVersion == version
                              select new { l.VideoId, l.HookTypePrimary, l.Format, Ai = a }).ToListAsync(ct);
            var pairs = rows.GroupBy(r => r.VideoId)
                .Select(g => g.OrderByDescending(r => r.Ai.Depth == AnalysisDepth.Full).ThenByDescending(r => r.Ai.AnalyzedAt).First())
                .Select(r => new LabelPair(r.VideoId, r.HookTypePrimary, r.Ai.HookTypePrimary, r.Format, r.Ai.Format))
                .ToList();
            var model = rows.Select(r => r.Ai.Model).Distinct().Order().FirstOrDefault();
            return new AccuracyResult(version, model, HookAccuracy.Compute(pairs));
        })
        .WithSummary("AI phân loại đúng bao nhiêu % so với nhãn gắn tay");

        var v = app.MapGroup("/api/videos").WithTags("Videos");

        v.MapPut("/{id}/label", async (string id, LabelInput input, TrendHubDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            // Người gắn có thể gõ "Question Hook" → slug "question_hook"; chỉ chấp nhận nhãn có trong bộ nhãn
            var hook = HookTaxonomy.Slugify(input.HookTypePrimary);
            var format = HookTaxonomy.Slugify(input.Format);
            if (hook is not null && !HookTaxonomy.IsHook(hook))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["hookTypePrimary"] = [$"Nhãn hook lạ: {hook}"] });
            if (format is not null && !HookTaxonomy.IsFormat(format))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["format"] = [$"Format lạ: {format}"] });
            if (!await db.Videos.AnyAsync(x => x.VideoId == id, ct)) return Results.NotFound();

            // Upsert: chưa có thì thêm, có rồi thì sửa
            var label = await db.VideoLabels.FirstOrDefaultAsync(l => l.VideoId == id, ct);
            if (label is null) db.VideoLabels.Add(label = new VideoLabel { VideoId = id });
            label.HookTypePrimary = hook;
            label.Format = format;
            label.Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
            label.LabeledAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return Results.Ok(new LabelDto(label.HookTypePrimary, label.Format, label.Note, label.LabeledAt));
        })
        .Produces<LabelDto>()
        .ProducesValidationProblem()
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Gắn/sửa nhãn tay cho 1 video (để đo độ chính xác AI)");

        v.MapDelete("/{id}/label", async (string id, TrendHubDbContext db, CancellationToken ct) =>
        {
            await db.VideoLabels.Where(l => l.VideoId == id).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        })
        .WithSummary("Xóa nhãn tay của 1 video");

        // Khung hình 0–3s đã cắt (frames/{id}/00.jpg…). n = thứ tự khung (0..5).
        app.MapGet("/api/media/frames/{videoId}/{n:int}", async (string videoId, int n, TrendHubDbContext db, IMediaStore store,
            HttpContext http, CancellationToken ct) =>
        {
            var keys = await db.VideoMediaFeatures.Where(f => f.VideoId == videoId).Select(f => f.FrameKeys).FirstOrDefaultAsync(ct);
            if (keys is null || n < 0 || n >= keys.Length || await store.GetAsync(keys[n], ct) is not { } file)
                return Results.NotFound();
            http.Response.Headers.CacheControl = "public, max-age=86400";
            return Results.Stream(file.Content, file.ContentType);
        })
        .WithTags("Media")
        .WithSummary("Khung hình thứ n trong 3 giây đầu của video (đã xóa sau 30 ngày → 404)");
    }

    private static TaxonomyLabel ToDto(HookTaxonomy.Label l) => new(l.Slug, l.Group, l.Vi, l.Definition);

    /// <summary>Số video có khung hình mà chưa có kết quả AI của bộ nhãn hiện tại (cùng điều kiện với HookAnalyzeService).</summary>
    private static Task<int> PendingFullAsync(TrendHubDbContext db, CancellationToken ct) =>
        db.VideoMediaFeatures.CountAsync(f => !db.VideoAnalyses.Any(a =>
            a.VideoId == f.VideoId && a.Depth == AnalysisDepth.Full && a.PromptVersion == HookTaxonomy.PromptVersion), ct);
}
