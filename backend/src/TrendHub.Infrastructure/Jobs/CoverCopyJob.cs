using System.ComponentModel;
using Hangfire;
using TrendHub.Infrastructure.Media;

namespace TrendHub.Infrastructure.Jobs;

/// <summary>
/// Chép ảnh bìa về S3 ngay sau job video/nhạc, trước khi link TikTok hết hạn.
/// Không tốn tiền Apify, chạy lại an toàn (chỉ lấy dòng chưa có cover_key) → để Hangfire retry mặc định.
/// </summary>
public sealed class CoverCopyJob(CoverCopyService covers)
{
    [DisableConcurrentExecution(timeoutInSeconds: 10 * 60)]
    [DisplayName("Chép ảnh bìa về S3")]
    public Task<CoverCopySummary> RunAsync(CancellationToken ct) => covers.RunAsync(ct);
}
