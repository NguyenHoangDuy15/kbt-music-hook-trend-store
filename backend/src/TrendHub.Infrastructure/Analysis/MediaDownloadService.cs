using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Media;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure.Persistence;

// Bước 7a (miễn phí): tải MP4 top video về S3.
// Đọc: analytics.video_score_weekly (hạng tuần mới nhất), core.video.play_url. Ghi: S3 videos/..., core.media_asset (kind Mp4).
// Gọi từ: MediaDownloadJob (đầu chuỗi phân tích: hằng tuần sau ScoreJob, hoặc POST /api/analysis/run).
namespace TrendHub.Infrastructure.Analysis;

public sealed record MediaDownloadSummary(DateOnly? Week, int Candidates, int Downloaded, int Failed, int NotVideo, long Bytes);

/// <summary>
/// Tải MP4 của top X% video tuần này về S3 (videos/{yyyy}/{ww}/{id}.mp4), giữ KeepMediaDays ngày.
/// Miễn phí: chỉ tải file công khai qua link actor đã trả. Link có chữ ký, hết hạn → phải chạy NGAY sau job video.
/// Link lỗi/hết hạn → bỏ qua; lần sau video được thấy lại có link mới thì tải tiếp.
/// </summary>
public sealed class MediaDownloadService(
    TrendHubDbContext db, IMediaStore store, IHttpClientFactory http, IOptions<AnalysisOptions> options,
    TimeProvider clock, ILogger<MediaDownloadService> log)
{
    public const string HttpClientName = "videos";

    private sealed record Item(string VideoId, string Url);
    private sealed record Saved(string VideoId, string Key, long Bytes, string Sha256);

    public async Task<MediaDownloadSummary> RunAsync(CancellationToken ct)
    {
        var o = options.Value;
        var week = await db.VideoScores.MaxAsync(s => (DateOnly?)s.Week, ct);
        if (week is null) return new MediaDownloadSummary(null, 0, 0, 0, 0, 0);

        // Top X% theo hạng trong tuần (chỉ video sạch có hạng). Bài ảnh không có video → bỏ.
        var eligible = await db.VideoScores.CountAsync(s => s.Week == week && s.Rank != null, ct);
        var topN = Math.Min(o.MaxDownloadsPerRun, (int)Math.Ceiling(eligible * o.TopPercent / 100));
        var items = await (from s in db.VideoScores
                           join v in db.Videos on s.VideoId equals v.VideoId
                           where s.Week == week && s.Rank != null && s.Rank <= topN && !v.IsPhoto && v.PlayUrl != null
                                 && !db.MediaAssets.Any(a => a.VideoId == v.VideoId && a.Kind == MediaKind.Mp4)
                           orderby s.Rank
                           select new Item(v.VideoId, v.PlayUrl!)).ToListAsync(ct);

        var saved = new ConcurrentBag<Saved>();
        int failed = 0, notVideo = 0;
        var client = http.CreateClient(HttpClientName);
        // Gom file theo năm/tuần ISO → dễ xem và dễ xóa tay cả tuần trong S3
        var folder = $"videos/{week.Value.Year}/{ISOWeek.GetWeekOfYear(week.Value.ToDateTime(TimeOnly.MinValue)):00}";

        await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = o.DownloadParallelism, CancellationToken = ct },
            async (item, token) =>
            {
                try
                {
                    using var resp = await client.GetAsync(item.Url, HttpCompletionOption.ResponseHeadersRead, token);
                    var type = resp.Content.Headers.ContentType?.MediaType ?? "";
                    if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength > o.MaxVideoBytes)
                    {
                        Interlocked.Increment(ref failed);
                        return;
                    }
                    // Bài ảnh (slideshow) chỉ có nhạc → link trả audio/mp4: không phải lỗi, chỉ là không có hình
                    if (!type.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
                    {
                        Interlocked.Increment(ref notVideo);
                        return;
                    }
                    var bytes = await resp.Content.ReadAsByteArrayAsync(token);
                    if (bytes.Length == 0 || bytes.Length > o.MaxVideoBytes) { Interlocked.Increment(ref failed); return; }
                    var key = $"{folder}/{item.VideoId}.mp4";
                    await store.PutAsync(key, bytes, "video/mp4", token);
                    saved.Add(new Saved(item.VideoId, key, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes))));
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !token.IsCancellationRequested)
                {
                    Interlocked.Increment(ref failed);
                }
            });

        // DbContext không an toàn đa luồng → ghi DB một lượt ở cuối
        var now = clock.GetUtcNow();
        foreach (var s in saved)
            db.MediaAssets.Add(new MediaAsset
            {
                VideoId = s.VideoId, Kind = MediaKind.Mp4, StorageKey = s.Key, Bytes = s.Bytes, Sha256 = s.Sha256,
                CreatedAt = now, DeleteAfter = now.AddDays(o.KeepMediaDays),
            });
        await db.SaveChangesAsync(ct);

        var summary = new MediaDownloadSummary(week, items.Count, saved.Count, failed, notVideo, saved.Sum(s => s.Bytes));
        log.LogInformation("Tải MP4 tuần {Week}: {Downloaded}/{Candidates} ({Bytes} byte), {Failed} lỗi, {NotVideo} không phải video",
            week, summary.Downloaded, summary.Candidates, summary.Bytes, summary.Failed, summary.NotVideo);
        return summary;
    }
}
