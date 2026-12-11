using System.ComponentModel;
using Hangfire;
using TrendHub.Domain;
using TrendHub.Infrastructure.Ingestion;

namespace TrendHub.Infrastructure.Jobs;

/// <summary>
/// Job Hangfire lấy hashtag trend US (Creative Center, 7 ngày) → seed tìm video.
/// Là mắt xích ĐẦU TIÊN của chuỗi hằng tuần (xem WeeklyPipelineJob).
/// </summary>
public sealed class HashtagTrendJob(HashtagTrendIngestionService ingestion)
{
    // Không tự retry: mỗi lần chạy lại = 1 run Apify mới = tốn tiền thêm
    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 30 * 60)]
    [DisplayName("Lấy hashtag trend US ({0})")]
    public Task<HashtagTrendSummary> RunAsync(IngestTrigger trigger, string requestedBy, CancellationToken ct)
        => ingestion.RunAsync(trigger, requestedBy, ct);
}
