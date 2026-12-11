using TrendHub.Domain;

namespace TrendHub.Application.Ingestion;

/// <summary>
/// Một video ở dạng NỘI BỘ, không phụ thuộc vendor. Mọi actor video (nextgensda hôm nay,
/// actor khác sau này) đều phải đổi output về record này.
/// Trường "?" = có thể thiếu (nguồn không trả) → khi upsert, null KHÔNG ghi đè giá trị cũ.
/// </summary>
/// <param name="VideoId">Id số của TikTok (dạng chuỗi) — khóa chống trùng.</param>
/// <param name="Url">Link chuẩn https://www.tiktok.com/@handle/video/id (bỏ tham số theo dõi).</param>
/// <param name="CreatedAt">Ngày đăng — dùng để bỏ video cũ hơn KeepMaxAgeDays.</param>
/// <param name="Plays">Lượt xem / thích / bình luận / chia sẻ / lưu TẠI LÚC LẤY → ghi vào video_snapshot.</param>
/// <param name="IsAd">Quảng cáo trả tiền (cờ của TikTok).</param>
/// <param name="IsPhoto">Bài ảnh (slideshow), không phải video.</param>
/// <param name="IsBranded">Hợp tác thương hiệu theo heuristic BrandedContent (#ad, #xyzpartner...).</param>
/// <param name="Channel">Kênh tìm ra video: Search / Hashtag / Sound / Feed.</param>
/// <param name="MusicOriginal">true = "original sound" do creator tự thu, không phải bài hát phát hành.</param>
public sealed record VideoRow(
    string VideoId,
    string Url,
    string? Caption,
    DateTimeOffset? CreatedAt,
    int? DurationS,
    string? AuthorId,
    string? AuthorHandle,
    string? AuthorNickname,
    bool? AuthorVerified,
    string? MusicId,
    string? MusicTitle,
    long? Plays,
    long? Likes,
    long? Comments,
    long? Shares,
    long? Saves,
    IReadOnlyList<string> Hashtags,
    bool IsAd,
    bool IsPhoto,
    bool IsBranded,
    string? CoverUrl,
    VideoChannel Channel,
    /// <summary>Giá trị seed đã tìm ra video: từ khóa, hashtag, hoặc music_id (kênh sound). Null với feed.</summary>
    string? SeedValue,
    // 3 trường nhạc dưới đây thêm ở Bước 5 (có giá trị mặc định để code cũ không phải sửa):
    // job video ghi luôn bài nhạc vào core.sound → danh sách 150 bài hot có tên bài cả với bài KHÔNG ở chart.
    string? MusicAuthor = null,
    int? MusicDurationS = null,
    bool? MusicOriginal = null,
    /// <summary>Link tải MP4 (có chữ ký, hết hạn) — Bước 7 tải về để phân tích 3 giây đầu.</summary>
    string? PlayUrl = null);

/// <summary>
/// Yêu cầu lấy video cho MỘT run actor. Giới hạn theo từng kênh để tổng không vượt <see cref="MaxItems"/>.
/// </summary>
public sealed record VideoCollectQuery(
    IReadOnlyList<string> Searches,
    IReadOnlyList<string> Hashtags,
    IReadOnlyList<string> Sounds,
    int FeedItems,
    int ItemsPerSearch,
    int ItemsPerSound,
    int PostedWithinDays,
    /// <summary>Trần số dòng của cả run: đây mới là giới hạn chi phí thật (giá tính theo dòng).</summary>
    int MaxItems,
    decimal MaxChargeUsd)
{
    public bool IsEmpty => Searches.Count == 0 && Hashtags.Count == 0 && Sounds.Count == 0 && FeedItems == 0;
}

/// <summary>Cổng vào cho mọi nguồn video (adapter pattern), giống ISoundChartSource.</summary>
public interface IVideoSource
{
    string Name { get; }
    string Actor { get; }
    /// <summary>Ước tính chi phí khi run trả đủ <paramref name="maxItems"/> dòng (trường hợp xấu nhất).</summary>
    decimal EstimateCostUsd(int maxItems);
    /// <summary>Trần chi phí gửi cho vendor. Có actor bắt buộc tối thiểu (nextgensda: $0.50).</summary>
    decimal ChargeCapUsd(decimal estimateUsd);
    /// <summary>
    /// Bắt đầu 1 run và trả về NGAY id run của vendor (chưa chờ xong).
    /// Tách riêng để service ghi id vào ingest_run trước khi chờ: nếu Worker chết / hết giờ chờ,
    /// vẫn biết run nào đã trả tiền để nhập lại sau (xem VideoIngestionService.ImportAsync).
    /// </summary>
    Task<string> StartAsync(VideoCollectQuery query, CancellationToken ct);
    /// <summary>Chờ run (mới hoặc cũ) kết thúc rồi đọc + map toàn bộ dataset. KHÔNG tốn thêm tiền.</summary>
    Task<SourceRunResult<VideoRow>> CollectAsync(string vendorRunId, CancellationToken ct);
}
