namespace TrendHub.Infrastructure.Analytics;

/// <summary>Cấu hình "Analytics" trong appsettings.json (Bước 5).</summary>
public sealed class AnalyticsOptions
{
    public const string Section = "Analytics";

    /// <summary>Số bài trong danh sách nhạc hot mỗi tuần.</summary>
    public int HotSoundCount { get; set; } = 150;

    /// <summary>Snowball: lấy hashtag từ top X% video điểm cao...</summary>
    public int SnowballTopPercent { get; set; } = 10;
    /// <summary>...nhưng ít nhất N video (tuần ít video thì 10% quá nhỏ để đếm hashtag).</summary>
    public int SnowballMinTopVideos { get; set; } = 30;
    /// <summary>Hashtag phải có ở ≥ N video điểm cao mới thành seed.</summary>
    public int SnowballMinVideos { get; set; } = 3;
    /// <summary>Tối đa bao nhiêu seed snowball mỗi tuần.</summary>
    public int SnowballMaxSeeds { get; set; } = 10;
}
