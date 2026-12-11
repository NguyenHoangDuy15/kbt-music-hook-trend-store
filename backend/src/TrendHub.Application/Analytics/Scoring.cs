using TrendHub.Application.Ingestion;

namespace TrendHub.Application.Analytics;

/// <summary>
/// Số liệu 1 bài nhạc trong 1 tuần (gom từ chart + video) — đầu vào để chấm điểm "nhạc hot".
/// </summary>
/// <param name="BestChartRank">Hạng tốt nhất trên Top 50 / Viral 50 trong tuần; null = không vào chart.</param>
/// <param name="Charts">Chart đã xuất hiện: "top50", "viral50".</param>
/// <param name="FromManualRefresh">Có dòng chart đến từ nút "Lấy thêm nhạc hot mới".</param>
/// <param name="IsNew">Chart đánh dấu bài mới vào bảng (chartIsNew).</param>
/// <param name="VideoCount">Số video US KHÁC NHAU dùng bài, thấy trong tuần.</param>
/// <param name="VideoPlays">Tổng view của các video đó — chỉ để phân hạng khi điểm bằng nhau.</param>
public sealed record SoundWeekStats(
    string MusicId,
    int? BestChartRank,
    IReadOnlyList<string> Charts,
    bool FromManualRefresh,
    bool IsNew,
    int VideoCount,
    long VideoPlays,
    bool? IsCommerceMusic);

/// <summary>Công thức điểm (PLAN.md mục 4). Hàm THUẦN để test và đổi trọng số dễ dàng.</summary>
public static class Scoring
{
    /// <summary>
    /// sound_score = 3·[có trong chart] + 2·(101 − hạng tốt nhất)/100 + ln(1 + số video) + [bài mới]
    ///   - Vào chart là tín hiệu mạnh nhất (TikTok tự xếp hạng toàn US) → +3.
    ///   - Hạng 1 được +2.0, hạng 50 được +1.02.
    ///   - Số video dùng ln: 1 video → 0.69, 10 → 2.40, 100 → 4.62 (bài phổ biến không lấn át quá mức).
    ///   - Bài mới vào chart → +1 (muốn bắt trend sớm).
    /// </summary>
    public static double SoundScore(SoundWeekStats s)
    {
        var inChart = s.BestChartRank is not null;
        return (inChart ? 3 : 0)
             + (s.BestChartRank is { } r ? 2.0 * (101 - r) / 100 : 0)
             + Math.Log(1 + s.VideoCount)
             + (s.IsNew ? 1 : 0);
    }

    /// <summary>Danh sách tag "nguồn" lưu vào weekly_hot_sound.sources để biết vì sao bài vào danh sách.</summary>
    public static string[] Sources(SoundWeekStats s)
    {
        var list = new List<string>(s.Charts);
        if (s.FromManualRefresh) list.Add("manual_refresh");
        if (s.VideoCount > 0) list.Add("video_usage");
        return list.ToArray();
    }

    /// <summary>
    /// Chọn top <paramref name="max"/> (150) bài: điểm cao trước; bằng điểm → nhiều view hơn trước;
    /// vẫn bằng → music_id (để kết quả luôn giống nhau giữa các lần chạy).
    /// </summary>
    public static IReadOnlyList<(SoundWeekStats Stats, double Score, int Rank)> RankHotSounds(
        IEnumerable<SoundWeekStats> candidates, int max)
    {
        return candidates
            .Select(s => (Stats: s, Score: SoundScore(s)))
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Stats.VideoPlays)
            .ThenBy(x => x.Stats.MusicId, StringComparer.Ordinal)
            .Take(max)
            .Select((x, i) => (x.Stats, x.Score, i + 1))
            .ToList();
    }
}

/// <summary>
/// Snowball: hashtag xuất hiện nhiều trong các video ĐIỂM CAO tuần này → seed tìm video tuần sau.
/// "Lăn cầu tuyết": video tốt → hashtag của nó → tìm thêm video cùng chủ đề → ...
/// </summary>
public static class Snowball
{
    /// <summary>
    /// Hashtag quá chung chung: có ở mọi video, tìm theo chúng chỉ ra video ngẫu nhiên, không ra chủ đề.
    /// </summary>
    public static readonly HashSet<string> GenericTags =
    [
        "fyp", "fy", "foryou", "foryoupage", "fypシ", "fypage", "viral", "trending", "trend", "tiktok",
        "xyzbca", "explore", "explorepage", "parati", "capcut", "duet", "stitch", "funny", "comedy",
        "love", "usa", "us", "america", "viralvideo", "blowthisup", "goviral", "4u", "foru",
    ];

    /// <param name="tagCounts">Hashtag → số video điểm cao có hashtag đó.</param>
    /// <param name="activeOtherSeeds">Hashtag đã là seed đang bật từ nguồn KHÁC (tay, Creative Center) → bỏ qua.</param>
    /// <param name="minVideos">Ít nhất bao nhiêu video có hashtag mới tính là chủ đề (tránh ngẫu nhiên).</param>
    public static IReadOnlyList<(string Tag, int Videos, int Rank)> Select(
        IReadOnlyDictionary<string, int> tagCounts, IReadOnlySet<string> activeOtherSeeds, int max, int minVideos)
    {
        return tagCounts
            .Where(kv => kv.Value >= minVideos)
            .Where(kv => !GenericTags.Contains(kv.Key))
            .Where(kv => !activeOtherSeeds.Contains(kv.Key))
            .Where(kv => !BrandedContent.Detect([kv.Key], null))   // #ad, #xyzpartner, #tiktokshop...
            .Where(kv => kv.Key.Length is >= 3 and <= 40)
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(max)
            .Select((kv, i) => (kv.Key, kv.Value, i + 1))
            .ToList();
    }
}
