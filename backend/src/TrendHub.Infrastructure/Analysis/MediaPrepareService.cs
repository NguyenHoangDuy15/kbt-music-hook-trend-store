using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analysis;
using TrendHub.Application.Media;
using TrendHub.Domain;
using TrendHub.Domain.Analytics;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure.Persistence;

// Bước 7a (miễn phí): MP4 → đặc trưng (độ dài, cắt cảnh, nhịp, lời nói, khung hình).
// Đọc: core.media_asset (Mp4) + file trên S3. Ghi: analytics.video_media_feature, S3 frames/..., core.media_asset (kind Frame).
// Gọi từ: MediaPrepareJob (sau MediaDownloadJob trong AnalysisChain).
namespace TrendHub.Infrastructure.Analysis;

public sealed record MediaPrepareSummary(int Candidates, int Prepared, int Failed, int WithSpeech, int Fast, int Medium, int Slow);

/// <summary>
/// Phần MIỄN PHÍ của phân tích: với mỗi MP4 đã tải mà chưa có đặc trưng (hoặc đặc trưng cũ version) →
/// ffmpeg (khung hình 0–3s, đếm cắt cảnh) + Whisper (lời nói vài giây đầu) → analytics.video_media_feature,
/// khung hình lên S3 (frames/{id}/00.jpg…, xóa cùng MP4 sau KeepMediaDays ngày).
/// Kết quả dùng được NGAY (nhịp cắt, câu nói mở đầu) kể cả khi chưa gắn AI nào.
/// </summary>
public sealed class MediaPrepareService(
    TrendHubDbContext db, IMediaStore store, IMediaExtractor extractor, ITranscriber transcriber,
    IOptions<AnalysisOptions> options, TimeProvider clock, ILogger<MediaPrepareService> log)
{
    private sealed record Item(string VideoId, string Mp4Key, DateTimeOffset? DeleteAfter);

    private sealed record Prepared(
        VideoMediaFeature Feature, List<(string Key, long Bytes)> Frames, DateTimeOffset? DeleteAfter);

    public async Task<MediaPrepareSummary> RunAsync(CancellationToken ct)
    {
        var o = options.Value;
        // Chọn MP4 chưa có đặc trưng, hoặc có nhưng làm bằng cách cắt cũ (đổi Version → làm lại cả kho)
        var version = FfmpegExtractor.Version;
        var items = await (from a in db.MediaAssets
                           where a.Kind == MediaKind.Mp4
                                 && !db.VideoMediaFeatures.Any(f => f.VideoId == a.VideoId && f.ExtractorVersion == version)
                           orderby a.CreatedAt descending
                           select new Item(a.VideoId, a.StorageKey, a.DeleteAfter)).Take(o.PrepareMaxPerRun).ToListAsync(ct);

        var results = new List<Prepared>();
        var failed = 0;
        var gate = new Lock();
        await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = o.PrepareParallelism, CancellationToken = ct },
            async (item, token) =>
            {
                // Mỗi video 1 thư mục tạm riêng (song song không giẫm lên nhau), xóa trong finally
                var work = Path.Combine(Path.GetTempPath(), "trendhub-media", item.VideoId + "-" + Guid.NewGuid().ToString("N")[..8]);
                try
                {
                    var p = await PrepareOneAsync(item, work, o, token);
                    lock (gate) results.Add(p);
                }
                catch (Exception e) when (e is not OperationCanceledException || !token.IsCancellationRequested)
                {
                    Interlocked.Increment(ref failed);
                    log.LogWarning("Chuẩn bị media lỗi {VideoId}: {Error}", item.VideoId, e.Message);
                }
                finally
                {
                    try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            });

        await SaveAsync(results, ct);
        var f = results.Select(r => r.Feature).ToList();
        var summary = new MediaPrepareSummary(items.Count, results.Count, failed, f.Count(x => x.Transcript is not null),
            f.Count(x => x.Pacing == Pacing.Fast), f.Count(x => x.Pacing == Pacing.Medium), f.Count(x => x.Pacing == Pacing.Slow));
        log.LogInformation("Chuẩn bị media: {Prepared}/{Candidates} xong, {Failed} lỗi, {Speech} có lời nói; nhịp nhanh/vừa/chậm {Fast}/{Medium}/{Slow}",
            summary.Prepared, summary.Candidates, summary.Failed, summary.WithSpeech, summary.Fast, summary.Medium, summary.Slow);
        return summary;
    }

    /// <summary>1 video: S3 → file tạm → ffmpeg → Whisper → đẩy khung hình lên S3 → dựng VideoMediaFeature (chưa lưu DB).</summary>
    private async Task<Prepared> PrepareOneAsync(Item item, string work, AnalysisOptions o, CancellationToken ct)
    {
        Directory.CreateDirectory(work);
        var mp4 = Path.Combine(work, "video.mp4");
        using (var file = await store.GetAsync(item.Mp4Key, ct) ?? throw new FileNotFoundException("Không thấy MP4 trong S3", item.Mp4Key))
        await using (var dst = File.Create(mp4))
            await file.Content.CopyToAsync(dst, ct);

        var media = await extractor.ExtractAsync(mp4, work, ct);

        var segments = media.WavPath is null ? [] : MediaMath.CleanSegments(await transcriber.TranscribeAsync(media.WavPath, ct));
        var hook = segments.Where(s => s.Start < 3).ToList();   // câu bắt đầu trong 3 giây đầu = câu hook nói ra

        var frames = new List<(string Key, long Bytes)>();
        var keys = new List<string>();
        for (var i = 0; i < media.Frames.Count; i++)
        {
            var key = $"frames/{item.VideoId}/{i:00}.jpg";
            var bytes = await File.ReadAllBytesAsync(media.Frames[i].Path, ct);
            await store.PutAsync(key, bytes, "image/jpeg", ct);
            frames.Add((key, bytes.Length));
            keys.Add(key);
        }

        // Nhịp = số lần cắt cảnh / giây → Slow / Medium / Fast theo ngưỡng trong AnalysisOptions
        double? cps = media.DurationS is > 0 ? Math.Round(media.CutTimes.Count / media.DurationS.Value, 3) : null;
        return new Prepared(new VideoMediaFeature
        {
            VideoId = item.VideoId,
            DurationS = media.DurationS is { } d ? Math.Round(d, 2) : null,
            CutCount = media.CutTimes.Count,
            CutsPerSec = cps,
            Pacing = MediaMath.ClassifyPacing(cps, o.PacingSlowBelow, o.PacingFastFrom),
            HasAudio = media.WavPath is not null,
            Transcript = MediaMath.JoinText(segments),
            Transcript03s = MediaMath.JoinText(hook),
            SpeechRatio = media.WavPath is null ? null : MediaMath.SpeechRatio(segments, o.AudioSeconds),
            FrameKeys = keys.ToArray(),
            ExtractorVersion = FfmpegExtractor.Version,
            ExtractedAt = clock.GetUtcNow(),
        }, frames, item.DeleteAfter);
    }

    /// <summary>Ghi DB một lượt ở cuối (DbContext không dùng được từ nhiều luồng song song).</summary>
    private async Task SaveAsync(List<Prepared> results, CancellationToken ct)
    {
        if (results.Count == 0) return;
        var ids = results.Select(r => r.Feature.VideoId).ToList();
        var existing = await db.VideoMediaFeatures.Where(f => ids.Contains(f.VideoId)).ToDictionaryAsync(f => f.VideoId, ct);
        var frameKeys = results.SelectMany(r => r.Frames.Select(f => f.Key)).ToList();
        var assets = await db.MediaAssets.Where(a => frameKeys.Contains(a.StorageKey)).ToDictionaryAsync(a => a.StorageKey, ct);
        var now = clock.GetUtcNow();

        foreach (var r in results)
        {
            // Đã có (version cũ) → ghi đè giá trị; chưa có → thêm mới
            if (existing.TryGetValue(r.Feature.VideoId, out var old)) db.Entry(old).CurrentValues.SetValues(r.Feature);
            else db.VideoMediaFeatures.Add(r.Feature);
            foreach (var (key, bytes) in r.Frames)
            {
                if (assets.TryGetValue(key, out var a)) { a.Bytes = bytes; a.CreatedAt = now; a.DeleteAfter = r.DeleteAfter; }
                else db.MediaAssets.Add(new MediaAsset
                {
                    VideoId = r.Feature.VideoId, Kind = MediaKind.Frame, StorageKey = key, Bytes = bytes,
                    CreatedAt = now, DeleteAfter = r.DeleteAfter,   // khung hình sống cùng MP4
                });
            }
        }
        await db.SaveChangesAsync(ct);
    }
}
