using System.ComponentModel;
using Hangfire;
using TrendHub.Domain;
using TrendHub.Infrastructure.Ingestion;

namespace TrendHub.Infrastructure.Jobs;

/// <summary>
/// Job Hangfire lấy Top 50 + Viral 50 US.
///  - Hằng tuần: WeeklyPipelineJob gọi RunAsync(Weekly, onlyNew:false)
///  - Nút bấm (Bước 5): Api enqueue RunAsync(Manual, onlyNew:true)
///
/// Job nằm ở Infrastructure (không phải Worker) để CẢ Api (đẩy job vào hàng đợi) lẫn Worker (chạy job)
/// cùng thấy được kiểu SoundChartJob.
/// </summary>
public sealed class SoundChartJob(SoundChartIngestionService ingestion)
{
    // Attempts = 0: KHÔNG tự retry — mỗi lần chạy lại là 1 run Apify mới = tốn tiền thêm.
    // Lỗi sẽ hiện đỏ trên dashboard để người xem quyết định bấm "Requeue".
    [AutomaticRetry(Attempts = 0)]
    // Không cho 2 lần lấy nhạc chạy chồng nhau (vd job tuần + nút bấm cùng lúc)
    [DisableConcurrentExecution(timeoutInSeconds: 30 * 60)]
    [DisplayName("Lấy chart nhạc US ({0}, onlyNew={1})")]
    public Task<SoundIngestSummary> RunAsync(IngestTrigger trigger, bool onlyNew, string requestedBy, CancellationToken ct)
        => ingestion.RunAsync(trigger, onlyNew, requestedBy, ct);
}
