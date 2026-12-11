using System.Text.Json;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using static TrendHub.Infrastructure.Json.JsonRead;

namespace TrendHub.Infrastructure.Apify.Videos;

/// <summary>
/// Đổi 1 dòng output của actor nextgensda/tiktok-scraper (outputFormat = "native") → VideoRow nội bộ.
/// Tên trường lấy từ file mẫu THẬT docs/samples/nextgensda.json (chạy 11/12/2026).
///
/// Những điều học được từ file mẫu:
///  - Dataset trộn nhiều loại dòng (dataType = video | sound | profile...) → chỉ map "video".
///  - Dòng từ feed (source = mobile-protobuf) KHÔNG có videoDuration → duration null không có nghĩa là ảnh.
///  - Kênh sound: trường "sound" là TÊN bài, không phải id → seed của kênh sound lấy từ musicId.
/// </summary>
internal static class NextgensdaMapper
{
    /// <summary>Dòng có phải video không. Thiếu trường dataType thì coi là video (định dạng cũ).</summary>
    public static bool IsVideo(JsonElement item) =>
        (Str(item, "dataType", "type") ?? "video").Equals("video", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Map 1 dòng. Mỗi trường thử LẦN LƯỢT nhiều tên (vd "diggCount" rồi "likeCount" rồi "stats.diggCount"):
    /// actor đổi tên trường thì vẫn đọc được, không phải sửa code ngay. Thiếu id → null (không map được).
    /// </summary>
    public static VideoRow? Map(JsonElement item)
    {
        if (!IsVideo(item)) return null;
        var id = Str(item, "id", "videoId", "awemeId");
        if (id is null) return null;

        var hashtags = ReadHashtags(item);
        var musicTitle = Str(item, "musicTitle", "music.title", "musicMeta.musicName");
        var duration = Double(item, "videoDuration", "duration", "videoMeta.duration");
        var channel = ParseChannel(Str(item, "discoveredBy"));
        var musicId = Str(item, "musicId", "music.id", "musicMeta.musicId");
        var handle = Str(item, "authorUniqueId", "authorMeta.name", "author.uniqueId");

        return new VideoRow(
            VideoId: id,
            // Tự dựng link chuẩn: trường "url" của actor là link m.tiktok.com kèm tham số theo dõi (u_code...)
            Url: handle is null ? $"https://www.tiktok.com/video/{id}" : $"https://www.tiktok.com/@{handle}/video/{id}",
            Caption: Str(item, "desc", "text", "caption"),
            CreatedAt: ReadCreatedAt(item),
            DurationS: duration is { } d ? (int)Math.Round(d) : null,
            AuthorId: Str(item, "authorId", "authorMeta.id", "author.id"),
            AuthorHandle: handle,
            AuthorNickname: Str(item, "authorNickname", "authorMeta.nickName", "author.nickname"),
            AuthorVerified: Bool(item, "authorVerified", "authorMeta.verified"),
            MusicId: musicId,
            MusicTitle: musicTitle,
            Plays: Long(item, "playCount", "stats.playCount"),
            Likes: Long(item, "diggCount", "likeCount", "stats.diggCount"),
            Comments: Long(item, "commentCount", "stats.commentCount"),
            Shares: Long(item, "shareCount", "stats.shareCount"),
            Saves: Long(item, "collectCount", "stats.collectCount"),
            Hashtags: hashtags,
            IsAd: Bool(item, "isAd", "isSponsored") ?? false,
            // Bài ảnh: ưu tiên cờ rõ ràng; nếu không có thì duration = 0 ĐÚNG BẰNG 0 (null ≠ ảnh, xem ghi chú class)
            IsPhoto: Bool(item, "isPhoto", "imagePost", "isSlideshow") ?? duration == 0,
            IsBranded: BrandedContent.Detect(hashtags, musicTitle),
            CoverUrl: PickCover(item),
            Channel: channel,
            SeedValue: channel switch
            {
                VideoChannel.Search => Str(item, "searchQuery"),
                VideoChannel.Hashtag => Str(item, "hashtag") is { } h ? BrandedContent.NormalizeTag(h) : null,
                VideoChannel.Sound => musicId,
                _ => null,
            },
            MusicAuthor: Str(item, "musicAuthor", "music.authorName", "musicMeta.musicAuthor"),
            MusicDurationS: Int(item, "musicDuration", "music.duration", "musicMeta.duration"),
            MusicOriginal: Bool(item, "musicOriginal", "music.original", "musicMeta.musicOriginal"),
            // videoPlayUrl trước: thử 20 video thật 11/12/2026 → 18 trả video/mp4 (2 còn lại là bài ảnh → audio/mp4);
            // videoDownloadUrl thì 9/20 lỗi (403/404/302).
            PlayUrl: Str(item, "videoPlayUrl", "videoDownloadUrl", "videoUrl"));
    }

    /// <summary>
    /// Ảnh bìa trình duyệt xem được. "videoCover" thường là HEIC (~95% video thật 11/12/2026) — Chrome/Firefox
    /// không hiển thị, .NET cũng không đọc được. Khi đó lấy "videoDynamicCover" (ảnh gốc JPEG/WebP/PNG).
    /// Không tự đổi đuôi .heic → .jpeg được: link có chữ ký, đổi là 403.
    /// </summary>
    internal static string? PickCover(JsonElement item)
    {
        var cover = Str(item, "videoCover", "cover", "videoMeta.coverUrl");
        if (cover is null || !cover.Contains(".heic", StringComparison.OrdinalIgnoreCase)) return cover;
        return Str(item, "videoDynamicCover") ?? cover;
    }

    /// <summary>
    /// "discoveredBy" cho biết actor tìm ra video qua kênh nào: search / hashtag / sound.
    /// Không có hoặc giá trị lạ → coi là Feed (dòng feed For You không có trường này).
    /// </summary>
    private static VideoChannel ParseChannel(string? discoveredBy) => discoveredBy?.ToLowerInvariant() switch
    {
        "search" => VideoChannel.Search,
        "hashtag" => VideoChannel.Hashtag,
        "sound" => VideoChannel.Sound,
        _ => VideoChannel.Feed,
    };

    /// <summary>Ngày đăng: ưu tiên chuỗi ISO ("createdAt"), không có thì đọc unix timestamp giây ("createdTs").</summary>
    private static DateTimeOffset? ReadCreatedAt(JsonElement item)
    {
        if (Str(item, "createdAt", "createTimeISO") is { } iso && DateTimeOffset.TryParse(iso, out var t)) return t;
        return Long(item, "createdTs", "createTime") is { } ts ? DateTimeOffset.FromUnixTimeSeconds(ts) : null;
    }

    /// <summary>
    /// Danh sách hashtag đã chuẩn hóa (chữ thường, không '#', không trùng).
    /// Chấp nhận cả mảng chuỗi ["fyp"] lẫn mảng object [{ "name": "fyp" }].
    /// </summary>
    private static IReadOnlyList<string> ReadHashtags(JsonElement item)
    {
        if (Find(item, "hashtags") is not { ValueKind: JsonValueKind.Array } arr) return [];
        var tags = new List<string>();
        foreach (var e in arr.EnumerateArray())
        {
            var raw = e.ValueKind switch
            {
                JsonValueKind.String => e.GetString(),
                JsonValueKind.Object => Str(e, "name", "title"),   // định dạng clockworks: [{ "name": "fyp" }]
                _ => null,
            };
            if (raw is not null && BrandedContent.NormalizeTag(raw) is { Length: > 0 } tag && !tags.Contains(tag))
                tags.Add(tag);
        }
        return tags;
    }

    /// <summary>Đọc số thực; số gửi dạng chuỗi ("15.3") cũng được. Dùng InvariantCulture để "." luôn là dấu thập phân.</summary>
    private static double? Double(JsonElement item, params string[] names) => Find(item, names) switch
    {
        { ValueKind: JsonValueKind.Number } e => e.GetDouble(),
        { ValueKind: JsonValueKind.String } e when double.TryParse(e.GetString(),
            System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v) => v,
        _ => null,
    };
}
