using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Media;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure.Persistence;

// Chép ảnh bìa (miễn phí). Đọc: core.video / core.sound có cover_url mà chưa có cover_key.
// Ghi: S3 covers/video|sound/{id}.jpg, cover_key, core.media_asset (kind Cover, chỉ cho video).
// Gọi từ: CoverCopyJob (sau VideoCollectJob hằng tuần, hoặc POST /api/media/covers/copy). Ảnh được GET /api/media/covers/{kind}/{id} phục vụ.
namespace TrendHub.Infrastructure.Media;

public sealed class CoverCopyOptions
{
    public const string Section = "Media:Covers";
    /// <summary>Tối đa bao nhiêu ảnh mỗi lần chạy (video + nhạc), mới thấy gần nhất trước.</summary>
    public int MaxPerRun { get; set; } = 1500;
    /// <summary>Số ảnh tải song song. Nhỏ để không bị CDN TikTok chặn.</summary>
    public int Parallelism { get; set; } = 4;
    /// <summary>Bỏ file lớn bất thường (ảnh gốc thật 70–430 KB).</summary>
    public int MaxBytes { get; set; } = 5 * 1024 * 1024;
    /// <summary>Thu nhỏ về chiều rộng này (px) trước khi lưu. Thẻ video trên web rộng ~180px → 360 đủ nét cả màn hình retina.</summary>
    public int MaxWidth { get; set; } = 360;
    public int JpegQuality { get; set; } = 80;
}

public sealed record CoverCopySummary(int Candidates, int Copied, int Failed, long Bytes);

/// <summary>
/// Chép ảnh bìa video + nhạc từ CDN TikTok về S3 của mình.
/// Vì sao: link ảnh bìa TikTok có chữ ký "x-expires", vài ngày là hết hạn → trang web sẽ toàn ảnh vỡ.
/// Không gọi Apify, không tốn tiền: chỉ tải ảnh công khai qua link actor đã trả về.
/// Link đã hết hạn → tải lỗi (403) → bỏ qua; lần sau video được thấy lại, link mới được ghi đè và chép tiếp.
/// </summary>
public sealed class CoverCopyService(
    TrendHubDbContext db, IMediaStore store, IHttpClientFactory http, IOptions<CoverCopyOptions> options,
    TimeProvider clock, ILogger<CoverCopyService> log)
{
    public const string HttpClientName = "covers";

    private sealed record Item(bool IsVideo, string Id, string Url);
    private sealed record Copied(Item Item, string Key, long Bytes, string Sha256);

    public async Task<CoverCopySummary> RunAsync(CancellationToken ct)
    {
        var o = options.Value;
        // Chỉ những dòng có link gốc mà chưa có bản sao (cover_key null)
        var videos = await db.Videos.Where(v => v.CoverKey == null && v.CoverUrl != null)
            .OrderByDescending(v => v.LastSeenAt).Take(o.MaxPerRun)
            .Select(v => new Item(true, v.VideoId, v.CoverUrl!)).ToListAsync(ct);
        var sounds = await db.Sounds.Where(s => s.CoverKey == null && s.CoverUrl != null)
            .OrderByDescending(s => s.LastSeen).Take(Math.Max(0, o.MaxPerRun - videos.Count))
            .Select(s => new Item(false, s.MusicId, s.CoverUrl!)).ToListAsync(ct);
        var items = videos.Concat(sounds).ToList();

        var done = new ConcurrentBag<Copied>();
        var failed = 0;
        var client = http.CreateClient(HttpClientName);

        // Tải + ghi S3 song song (S3 client an toàn đa luồng). DbContext KHÔNG an toàn đa luồng
        // → chỉ gom kết quả, cập nhật DB một lượt ở cuối.
        await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = o.Parallelism, CancellationToken = ct },
            async (item, token) =>
            {
                try
                {
                    using var resp = await client.GetAsync(item.Url, HttpCompletionOption.ResponseHeadersRead, token);
                    var type = resp.Content.Headers.ContentType?.MediaType ?? "";
                    if (!resp.IsSuccessStatusCode || !type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                        || resp.Content.Headers.ContentLength > o.MaxBytes)
                    {
                        Interlocked.Increment(ref failed);
                        return;
                    }
                    var original = await resp.Content.ReadAsByteArrayAsync(token);
                    if (original.Length == 0 || original.Length > o.MaxBytes) { Interlocked.Increment(ref failed); return; }
                    // Thu nhỏ + đổi sang JPEG (mọi trình duyệt đều xem được). HEIC → null → tính là lỗi.
                    var bytes = Thumbnail.ToJpeg(original, o.MaxWidth, o.JpegQuality);
                    if (bytes is null) { Interlocked.Increment(ref failed); return; }

                    var key = $"covers/{(item.IsVideo ? "video" : "sound")}/{item.Id}.jpg";
                    await store.PutAsync(key, bytes, "image/jpeg", token);
                    done.Add(new Copied(item, key, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes))));
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !token.IsCancellationRequested)
                {
                    Interlocked.Increment(ref failed);
                }
            });

        await SaveAsync(done.ToList(), ct);
        var summary = new CoverCopySummary(items.Count, done.Count, failed, done.Sum(d => d.Bytes));
        log.LogInformation("Ảnh bìa: {Copied}/{Candidates} đã chép ({Bytes} byte), {Failed} lỗi (thường là link hết hạn)",
            summary.Copied, summary.Candidates, summary.Bytes, summary.Failed);
        return summary;
    }

    /// <summary>Cập nhật cover_key + media_asset cho mọi ảnh đã chép, một lượt.</summary>
    private async Task SaveAsync(List<Copied> copied, CancellationToken ct)
    {
        if (copied.Count == 0) return;
        var now = clock.GetUtcNow();
        var videoIds = copied.Where(c => c.Item.IsVideo).Select(c => c.Item.Id).ToList();
        var soundIds = copied.Where(c => !c.Item.IsVideo).Select(c => c.Item.Id).ToList();
        var videos = await db.Videos.Where(v => videoIds.Contains(v.VideoId)).ToDictionaryAsync(v => v.VideoId, ct);
        var sounds = await db.Sounds.Where(s => soundIds.Contains(s.MusicId)).ToDictionaryAsync(s => s.MusicId, ct);
        var keys = copied.Select(c => c.Key).ToList();
        var assets = await db.MediaAssets.Where(a => keys.Contains(a.StorageKey)).ToDictionaryAsync(a => a.StorageKey, ct);

        foreach (var c in copied)
        {
            if (c.Item.IsVideo && videos.TryGetValue(c.Item.Id, out var v))
            {
                v.CoverKey = c.Key;
                // media_asset chỉ gắn với video (có khóa ngoại video_id); ảnh bìa nhạc chỉ ghi sound.cover_key
                if (assets.TryGetValue(c.Key, out var a)) { a.Bytes = c.Bytes; a.Sha256 = c.Sha256; a.CreatedAt = now; }
                else db.MediaAssets.Add(new MediaAsset
                {
                    VideoId = v.VideoId, Kind = MediaKind.Cover, StorageKey = c.Key, Bytes = c.Bytes, Sha256 = c.Sha256,
                    CreatedAt = now, DeleteAfter = null,   // ảnh bìa nhẹ → giữ mãi
                });
            }
            else if (!c.Item.IsVideo && sounds.TryGetValue(c.Item.Id, out var s))
                s.CoverKey = c.Key;
        }
        await db.SaveChangesAsync(ct);
    }
}
