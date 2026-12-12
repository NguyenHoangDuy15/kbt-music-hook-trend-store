using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TrendHub.Application.Media;
using TrendHub.Infrastructure.Persistence;

// Dọn file nặng hết hạn. Đọc/xóa: core.media_asset + file trên S3. Gọi từ: RetentionJob (mỗi ngày 03:30 giờ New York).
namespace TrendHub.Infrastructure.Analysis;

public sealed record RetentionSummary(int Deleted, long Bytes, int Failed);

/// <summary>
/// Dọn file hết hạn (media_asset.delete_after &lt; bây giờ): MP4 + khung hình sau KeepMediaDays ngày.
/// Kết quả phân tích (video_media_feature, video_analysis) GIỮ MÃI — chỉ file nặng bị xóa.
/// Ảnh bìa có delete_after = null → không bao giờ bị xóa.
/// </summary>
public sealed class RetentionService(TrendHubDbContext db, IMediaStore store, TimeProvider clock, ILogger<RetentionService> log)
{
    public async Task<RetentionSummary> RunAsync(CancellationToken ct, int batch = 2000)
    {
        var now = clock.GetUtcNow();
        var expired = await db.MediaAssets.Where(a => a.DeleteAfter != null && a.DeleteAfter < now)
            .OrderBy(a => a.DeleteAfter).Take(batch).ToListAsync(ct);
        int failed = 0;
        long bytes = 0;
        foreach (var a in expired)
        {
            try
            {
                await store.DeleteAsync(a.StorageKey, ct);   // xóa file trước, dòng DB sau: lỗi giữa chừng → lần sau thử lại
                bytes += a.Bytes;
                db.MediaAssets.Remove(a);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failed++;
                log.LogWarning("Không xóa được {Key}: {Error}", a.StorageKey, e.Message);
            }
        }
        await db.SaveChangesAsync(ct);
        var summary = new RetentionSummary(expired.Count - failed, bytes, failed);
        log.LogInformation("Dọn media hết hạn: xóa {Deleted} file ({Bytes} byte), {Failed} lỗi", summary.Deleted, summary.Bytes, summary.Failed);
        return summary;
    }
}
