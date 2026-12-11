using System.ComponentModel;
using Hangfire;
using TrendHub.Infrastructure.Analysis;

namespace TrendHub.Infrastructure.Jobs;

// Bước 7. Ba job miễn phí + một job gọi "ổ cắm" AI. Đều chạy lại an toàn (chỉ lấy việc chưa làm).

/// <summary>Tải MP4 top 10% của tuần về S3. Phải chạy sớm: link MP4 hết hạn.</summary>
public sealed class MediaDownloadJob(MediaDownloadService service)
{
    [DisableConcurrentExecution(timeoutInSeconds: 30 * 60)]
    [DisplayName("Tải MP4 top video")]
    public Task<MediaDownloadSummary> RunAsync(CancellationToken ct) => service.RunAsync(ct);
}

/// <summary>ffmpeg + Whisper: khung hình 0–3s, nhịp cắt cảnh, lời nói mở đầu.</summary>
public sealed class MediaPrepareJob(MediaPrepareService service)
{
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 60)]
    [DisplayName("Cắt khung hình + nghe lời (ffmpeg, Whisper)")]
    public Task<MediaPrepareSummary> RunAsync(CancellationToken ct) => service.RunAsync(ct);
}

/// <summary>
/// Gửi video cho AI đang cắm vào ổ IHookAnalyzer. Chưa cắm → xong ngay, không làm gì.
/// Không tự retry: AI trả phí, lỗi thì để lần chạy sau làm tiếp (chỉ video chưa có kết quả).
/// </summary>
public sealed class HookAnalyzeJob(HookAnalyzeService service)
{
    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 60)]
    [DisplayName("Phân loại hook (AI)")]
    public Task<HookAnalyzeSummary> RunAsync(CancellationToken ct) => service.RunAsync(ct);

    /// <summary>Nút "Chạy AI" trên web: chỉ phân loại tối đa <paramref name="limit"/> video có khung hình.</summary>
    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 60)]
    [DisplayName("Phân loại hook (AI, tối đa {0} video)")]
    public Task<HookAnalyzeSummary> RunLimitedAsync(int limit, CancellationToken ct) => service.RunAsync(limit, ct);
}

/// <summary>Hằng ngày: xóa MP4 + khung hình quá hạn giữ.</summary>
public sealed class RetentionJob(RetentionService service)
{
    public const string RecurringId = "media-retention";
    public const string Cron = "30 3 * * *";   // 03:30 mỗi ngày (giờ New York), lúc không có job nào khác

    [DisableConcurrentExecution(timeoutInSeconds: 30 * 60)]
    [DisplayName("Dọn MP4/khung hình hết hạn")]
    public Task<RetentionSummary> RunAsync(CancellationToken ct) => service.RunAsync(ct);
}

/// <summary>Xếp chuỗi tải → cắt → phân loại sau 1 job có sẵn (dùng chung cho chuỗi hằng tuần và nút chạy tay).</summary>
public static class AnalysisChain
{
    public sealed record Ids(string Download, string Prepare, string Analyze);

    /// <summary>after = null → bắt đầu ngay.</summary>
    public static Ids Enqueue(IBackgroundJobClient jobs, string? after)
    {
        var download = after is null
            ? jobs.Enqueue<MediaDownloadJob>(j => j.RunAsync(CancellationToken.None))
            : jobs.ContinueJobWith<MediaDownloadJob>(after, j => j.RunAsync(CancellationToken.None), JobContinuationOptions.OnAnyFinishedState);
        // OnAnyFinishedState: tải lỗi vài video vẫn cắt/phân loại được những video đã có
        var prepare = jobs.ContinueJobWith<MediaPrepareJob>(download, j => j.RunAsync(CancellationToken.None),
            JobContinuationOptions.OnAnyFinishedState);
        var analyze = jobs.ContinueJobWith<HookAnalyzeJob>(prepare, j => j.RunAsync(CancellationToken.None),
            JobContinuationOptions.OnAnyFinishedState);
        return new Ids(download, prepare, analyze);
    }
}
