using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analysis;
using TrendHub.Application.Media;
using TrendHub.Domain;
using TrendHub.Domain.Analytics;
using TrendHub.Infrastructure.Persistence;

// Bước 7b: phân loại hook bằng AI cho các video chưa có kết quả với bộ nhãn (prompt_version) hiện tại.
// Đọc: analytics.video_media_feature, video_score_weekly, core.video/video_hashtag/sound, khung hình trên S3.
// Ghi: analytics.video_analysis (tiền từng lần gọi được ClaudeJsonCaller ghi riêng vào raw.llm_call).
// Gọi từ: HookAnalyzeJob (chuỗi phân tích hằng tuần, POST /api/analysis/run, POST /api/analysis/classify?limit=N).
namespace TrendHub.Infrastructure.Analysis;

public sealed record HookAnalyzeSummary(
    string Analyzer, bool Ready, int FullCandidates, int MetadataCandidates, int Analyzed, int Failed, string? Note,
    long InputTokens = 0, long OutputTokens = 0, decimal CostUsd = 0);

/// <summary>
/// Gửi video cho AI qua "ổ cắm" IHookAnalyzer rồi lưu analytics.video_analysis.
/// Không biết (và không cần biết) AI nào đang cắm: chỉ cần IsReady, AnalyzeAsync và khuôn HookResult.
/// Chưa cắm AI (Analyzer = "none") → trả Ready = false, không gọi gì, không lỗi: phần miễn phí vẫn chạy đủ.
///   Full: video đã có đặc trưng media (top 10%) → khung hình + lời nói.
///   Metadata: video sạch khác của tuần (chỉ caption/hashtag/nhạc), số lượng theo MetadataMaxPerRun.
/// </summary>
public sealed class HookAnalyzeService(
    TrendHubDbContext db, IMediaStore store, IHookAnalyzer analyzer, IOptions<AnalysisOptions> options,
    TimeProvider clock, ILogger<HookAnalyzeService> log)
{
    public Task<HookAnalyzeSummary> RunAsync(CancellationToken ct) => RunAsync(limit: null, ct);

    /// <summary>limit: chỉ phân tích tối đa N video có khung hình (nút "chạy thử" trên web), bỏ phần metadata.</summary>
    public async Task<HookAnalyzeSummary> RunAsync(int? limit, CancellationToken ct)
    {
        var o = options.Value;
        var version = HookTaxonomy.PromptVersion;
        if (!analyzer.IsReady)
        {
            var note = $"Chưa gắn AI (Analysis:Analyzer = \"{analyzer.Name}\"{(analyzer.NotReadyReason is { } why ? ", " + why : "")}) → bỏ qua phân loại hook. Phần miễn phí vẫn chạy.";
            log.LogInformation("{Note}", note);
            return new HookAnalyzeSummary(analyzer.Name, false, 0, 0, 0, 0, note);
        }

        // 1) Video phân tích SÂU: đã có khung hình + lời nói (top 10% được tải MP4) mà chưa có kết quả Full của prompt hiện tại
        var full = await db.VideoMediaFeatures
            .Where(f => !db.VideoAnalyses.Any(a => a.VideoId == f.VideoId && a.Depth == AnalysisDepth.Full && a.PromptVersion == version))
            .OrderByDescending(f => f.ExtractedAt).Take(Math.Min(limit ?? int.MaxValue, o.AnalyzeMaxPerRun)).ToListAsync(ct);

        // 2) Video phân tích NHẸ (chỉ chữ): video xếp hạng trong tuần mới nhất nhưng không có MP4; bị bỏ khi chạy có limit
        var week = await db.VideoScores.MaxAsync(s => (DateOnly?)s.Week, ct);
        var metaIds = new List<string>();
        var metaLimit = limit is null ? Math.Min(o.MetadataMaxPerRun, o.AnalyzeMaxPerRun - full.Count) : 0;
        if (week is not null && metaLimit > 0)
            metaIds = await db.VideoScores
                .Where(s => s.Week == week && s.Rank != null
                            && !db.VideoMediaFeatures.Any(f => f.VideoId == s.VideoId)
                            && !db.VideoAnalyses.Any(a => a.VideoId == s.VideoId && a.PromptVersion == version))
                .OrderBy(s => s.Rank).Take(metaLimit).Select(s => s.VideoId).ToListAsync(ct);

        int analyzed = 0, failed = 0;
        var usage = new Usage();
        foreach (var f in full)
            if (await AnalyzeOneAsync(f.VideoId, AnalysisDepth.Full, f, usage, ct)) analyzed++; else failed++;
        foreach (var id in metaIds)
            if (await AnalyzeOneAsync(id, AnalysisDepth.Metadata, null, usage, ct)) analyzed++; else failed++;

        var errorNote = usage.FirstError is { } err ? $"Lỗi đầu tiên: {err}" : null;
        var summary = new HookAnalyzeSummary(analyzer.Name, true, full.Count, metaIds.Count, analyzed, failed, errorNote,
            usage.Input, usage.Output, Math.Round(usage.Cost, 4));
        log.LogInformation("Phân tích hook ({Analyzer}/{Model}): {Analyzed} xong, {Failed} lỗi (sâu {Full}, metadata {Meta}), tốn ${Cost}",
            analyzer.Name, analyzer.Model, analyzed, failed, full.Count, metaIds.Count, summary.CostUsd);
        return summary;
    }

    /// <summary>Cộng dồn token/tiền của cả lô + lỗi đầu tiên (để hiện lên web).</summary>
    private sealed class Usage { public long Input; public long Output; public decimal Cost; public string? FirstError; }

    /// <summary>Phân tích + lưu 1 video. Lưu ngay từng video: AI lỗi giữa chừng không mất kết quả đã có.</summary>
    private async Task<bool> AnalyzeOneAsync(string videoId, AnalysisDepth depth, VideoMediaFeature? feature, Usage usage, CancellationToken ct)
    {
        try
        {
            var input = await BuildInputAsync(videoId, depth, feature, ct);
            var r = await analyzer.AnalyzeAsync(input, ct);
            usage.Input += r.InputTokens;   // đã gọi AI là đã tốn tiền, kể cả khi lưu lỗi sau đó
            usage.Output += r.OutputTokens;
            usage.Cost += r.CostUsd;
            db.VideoAnalyses.Add(new VideoAnalysis
            {
                // Mọi nhãn AI trả về đều qua HookTaxonomy.Normalize*: sai chính tả / nhãn lạ → slug chuẩn hoặc "other"
                VideoId = videoId,
                Depth = depth,
                Model = analyzer.Model,
                PromptVersion = HookTaxonomy.PromptVersion,
                HookTypePrimary = HookTaxonomy.NormalizeHook(r.HookTypePrimary),
                HookTypesSecondary = r.HookTypesSecondary.Select(HookTaxonomy.NormalizeHook).OfType<string>().Distinct().ToArray(),
                HookText = r.HookText,
                HookTemplate = r.HookTemplate,
                HookModality = HookTaxonomy.NormalizeOption(r.HookModality, HookTaxonomy.Modalities),
                Format = HookTaxonomy.NormalizeFormat(r.Format),
                ShotScale = HookTaxonomy.NormalizeOption(r.ShotScale, HookTaxonomy.ShotScales),
                Pov = HookTaxonomy.NormalizeOption(r.Pov, HookTaxonomy.Povs),
                MusicRole = HookTaxonomy.NormalizeOption(r.MusicRole, HookTaxonomy.MusicRoles),
                Emotion = HookTaxonomy.NormalizeOption(r.Emotion, HookTaxonomy.Emotions),
                CtaType = HookTaxonomy.NormalizeOption(r.CtaType, HookTaxonomy.CtaTypes),
                ProductCategory = r.ProductCategory,
                OnScreenText = r.OnScreenText,
                Transcript03s = feature?.Transcript03s,
                CutsPerSec = feature?.CutsPerSec,
                SpeechRatio = feature?.SpeechRatio,
                Confidence = r.Confidence is { } c ? Math.Clamp(c, 0, 1) : null,
                RawJson = r.RawJson,
                AnalyzedAt = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();   // bỏ dòng lỗi để lần lưu video sau không kéo theo nó
            log.LogWarning("Phân tích hook lỗi {VideoId}: {Error}", videoId, e.Message);
            usage.FirstError ??= e.Message;   // hiện trên web (toast) để khỏi phải đọc log
            return false;
        }
    }

    /// <summary>Gom dữ kiện gửi AI: caption, hashtag, tên nhạc, lời nói, nhịp cắt và (nếu Full) các khung hình JPEG từ S3.</summary>
    private async Task<HookInput> BuildInputAsync(string videoId, AnalysisDepth depth, VideoMediaFeature? feature, CancellationToken ct)
    {
        var v = await db.Videos.AsNoTracking().FirstAsync(x => x.VideoId == videoId, ct);
        var tags = await db.VideoHashtags.Where(h => h.VideoId == videoId).Select(h => h.Tag).ToListAsync(ct);
        var sound = v.MusicId is null ? null
            : await db.Sounds.AsNoTracking().Where(s => s.MusicId == v.MusicId).Select(s => new { s.Title, s.IsOriginal }).FirstOrDefaultAsync(ct);

        var frames = new List<HookFrame>();
        if (feature is not null)
        {
            var o = options.Value;
            var step = o.FrameSeconds / o.FrameCount;   // khung i nằm ở giây i*step (vd 6 khung trong 3 giây → 0; 0,5; 1; ...)
            for (var i = 0; i < feature.FrameKeys.Length; i++)
            {
                using var file = await store.GetAsync(feature.FrameKeys[i], ct);
                if (file is null) continue;   // khung hình đã bị dọn → gửi ít khung hơn
                using var ms = new MemoryStream();
                await file.Content.CopyToAsync(ms, ct);
                frames.Add(new HookFrame(Math.Round(i * step, 2), ms.ToArray()));
            }
        }
        return new HookInput(videoId, depth, v.Caption, tags, sound?.Title, sound?.IsOriginal,
            feature?.DurationS ?? v.DurationS, feature?.Transcript, feature?.CutsPerSec, frames);
    }
}

/// <summary>Phích "trống": chưa gắn AI nào. IsReady = false → HookAnalyzeService bỏ qua, không gọi AnalyzeAsync.</summary>
public sealed class NoHookAnalyzer : IHookAnalyzer
{
    public string Name => "none";
    public string Model => "none";
    public bool IsReady => false;
    public string? NotReadyReason => null;
    public decimal EstimatedUsdPerVideo => 0;
    public Task<HookResult> AnalyzeAsync(HookInput input, CancellationToken ct) =>
        throw new InvalidOperationException("Chưa gắn AI phân loại hook (Analysis:Analyzer = \"none\").");
}
