namespace TrendHub.Domain.Core;

// Schema: core — dữ liệu đã chuẩn hóa, không còn phụ thuộc vendor nào.

/// <summary>Hashtag / từ khóa / sound dùng để đi tìm video.</summary>
public class Seed
{
    public long Id { get; set; }
    public SeedKind Kind { get; set; }
    public required string Value { get; set; }           // "skincare", "morning routine", music_id...
    public SeedSource Source { get; set; }
    public int? Rank { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset? LastUsed { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Creator TikTok. FollowerCount có thể null (nextgensda không trả).</summary>
public class Author
{
    public required string Id { get; set; }              // id số của TikTok (dạng chuỗi)
    public string? UniqueId { get; set; }                // @handle
    public string? Nickname { get; set; }
    public long? FollowerCount { get; set; }
    public bool? Verified { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Một bài nhạc / sound TikTok (khóa = music_id của TikTok).</summary>
public class Sound
{
    public required string MusicId { get; set; }
    public string? Title { get; set; }
    public string? AuthorName { get; set; }
    public bool? IsOriginal { get; set; }                // original sound của creator
    public bool? IsCommerceMusic { get; set; }           // thuộc Commercial Music Library
    public bool? HasCommerceRight { get; set; }          // được dùng cho nội dung thương mại
    public int? DurationS { get; set; }
    public string? CoverUrl { get; set; }                // link gốc (sẽ hết hạn)
    public string? CoverKey { get; set; }                // bản sao trong S3 (bền)
    public string? SpotifyId { get; set; }
    public string? AppleId { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
}

/// <summary>Một dòng của bảng xếp hạng Top 50 / Viral 50 US tại một thời điểm.</summary>
public class SoundChartEntry
{
    public long Id { get; set; }
    public SoundChart Chart { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public int Rank { get; set; }
    public int? PrevRank { get; set; }
    public int? RankChange { get; set; }
    public bool IsNew { get; set; }
    public long? UsageCount { get; set; }                // số video dùng bài (theo actor)
    public long? UsageGain { get; set; }
    public required string MusicId { get; set; }
    public Sound? Sound { get; set; }
    public long RunId { get; set; }
}

/// <summary>Một video TikTok (khóa = video_id). Chỉ có 1 dòng dù thấy nhiều lần → chống trùng.</summary>
public class Video
{
    public required string VideoId { get; set; }
    public required string Url { get; set; }
    public string? AuthorId { get; set; }
    public string? Caption { get; set; }
    public int? DurationS { get; set; }
    public DateTimeOffset? CreatedAtTiktok { get; set; }
    public string? MusicId { get; set; }                 // nối sang Sound (tham chiếu mềm, xem guide 02)
    public string? Language { get; set; }
    public bool IsAd { get; set; }
    public bool IsPhoto { get; set; }                    // bài dạng ảnh/slideshow
    /// <summary>
    /// Có dấu hiệu nội dung thương mại/hợp tác thương hiệu (#ad, #sponsored, #xxxpartner, nhạc "Promoted Music").
    /// Cần riêng vì cờ IsAd của vendor chỉ bắt quảng cáo trả tiền, không bắt video hợp tác (vd #jcppartner).
    /// </summary>
    public bool IsBranded { get; set; }
    public UsConfidence UsConfidence { get; set; }
    public string? CoverUrl { get; set; }
    public string? CoverKey { get; set; }
    /// <summary>
    /// Link tải MP4 (videoPlayUrl của actor, có chữ ký → hết hạn sau vài giờ–vài ngày). MediaDownloadJob (Bước 7)
    /// tải ngay sau khi lấy video. Mỗi lần thấy lại video, link mới ghi đè link cũ.
    /// </summary>
    public string? PlayUrl { get; set; }
    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }

    public List<VideoHashtag> Hashtags { get; set; } = [];
    public List<VideoSnapshot> Snapshots { get; set; } = [];
}

public class VideoHashtag
{
    public required string VideoId { get; set; }
    public required string Tag { get; set; }             // chữ thường, không có dấu #
}

/// <summary>Mỗi lần một video được thấy ở một run (nguồn gốc / provenance).</summary>
public class VideoSource
{
    public long Id { get; set; }
    public required string VideoId { get; set; }
    public required string Source { get; set; }          // vd "nextgensda"
    public long? SeedId { get; set; }
    /// <summary>Kênh tìm ra video (feed/search/hashtag/sound) → đo kênh nào cho video tốt nhất.</summary>
    public VideoChannel? Channel { get; set; }
    public long RunId { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
}

/// <summary>Số liệu tương tác tại một thời điểm → tính tốc độ tăng view (velocity).</summary>
public class VideoSnapshot
{
    public long Id { get; set; }
    public required string VideoId { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public long? Plays { get; set; }
    public long? Likes { get; set; }
    public long? Comments { get; set; }
    public long? Shares { get; set; }
    public long? Saves { get; set; }
    public long RunId { get; set; }
}

/// <summary>File đã lưu trong S3 (MP4 top 10%, audio, khung hình, ảnh bìa).</summary>
public class MediaAsset
{
    public long Id { get; set; }
    public required string VideoId { get; set; }
    public MediaKind Kind { get; set; }
    public required string StorageKey { get; set; }      // đường dẫn trong bucket
    public long Bytes { get; set; }
    public string? Sha256 { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeleteAfter { get; set; }     // RetentionJob xóa MP4 sau 30 ngày
}
