using System.ComponentModel;
using Hangfire;
using Microsoft.Extensions.Options;
using TrendHub.Domain;
using TrendHub.Infrastructure.Apify;
using TrendHub.Infrastructure.Ingestion;

namespace TrendHub.Infrastructure.Jobs;

/// <summary>
/// Job Hangfire lấy video TikTok US.
///  - Hằng tuần: WeeklyPipelineJob nối SAU job nhạc (cần danh sách nhạc hot mới nhất).
///  - Nút bấm (Bước 5): Api enqueue RunManualAsync cho 1 từ khóa / hashtag / sound.
/// </summary>
public sealed class VideoCollectJob(VideoCollectPlanner planner, VideoIngestionService ingestion, IOptions<ApifyOptions> apify)
{
    /// <summary>Chốt chặn cuối: job còn sót trong hàng đợi / bấm Requeue khi video đang tắt → từ chối, không gọi Apify.</summary>
    private void EnsureEnabled()
    {
        if (!apify.Value.VideoActor.Enabled)
            throw new InvalidOperationException("Lấy video đang tắt (Apify:VideoActor:Enabled = false)");
    }

    [AutomaticRetry(Attempts = 0)]   // chạy lại = 1 run Apify mới = tốn tiền → để người xem bấm Requeue
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 60)]
    [DisplayName("Lấy video US ({0})")]
    public async Task<VideoIngestSummary> RunWeeklyAsync(IngestTrigger trigger, string requestedBy, CancellationToken ct)
    {
        EnsureEnabled();
        var plan = await planner.BuildWeeklyAsync(ct);
        return await ingestion.RunAsync(trigger, plan, requestedBy, ct);
    }

    /// <summary>
    /// Nhập lại 1 run Apify ĐÃ chạy (không tốn tiền) — khi job trước lỗi sau lúc run đã trả tiền.
    /// Gọi qua: POST /api/ingest/videos/import?apifyRunId=...&amp;ingestRunId=...
    /// </summary>
    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 60)]
    [DisplayName("Nhập lại run video {0}")]
    public async Task<VideoIngestSummary> ImportAsync(string apifyRunId, long? ingestRunId, string requestedBy, CancellationToken ct)
    {
        var plan = await planner.BuildSeedLookupAsync(ct);
        return await ingestion.ImportAsync(apifyRunId, ingestRunId, plan, requestedBy, ct);
    }

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 60)]
    [DisplayName("Lấy thêm video: {0} \"{1}\"")]
    public async Task<VideoIngestSummary> RunManualAsync(SeedKind kind, string value, string requestedBy, CancellationToken ct)
    {
        EnsureEnabled();
        var plan = await planner.BuildManualAsync(kind, value, ct);
        return await ingestion.RunAsync(IngestTrigger.Manual, plan, requestedBy, ct);
    }
}
