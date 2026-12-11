using System.Text.Json;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using static TrendHub.Infrastructure.Json.JsonRead;

namespace TrendHub.Infrastructure.Apify.Sounds;

/// <summary>
/// Đổi 1 item output của actor khadinakbar/tiktok-sound-scraper → SoundChartRow nội bộ.
/// Tên trường lấy theo trang actor (clipId, chartRank, chartRankChange, chartIsNew, isCommerceMusic...);
/// mỗi trường liệt kê thêm vài tên dự phòng phòng khi actor đổi tên.
/// Item không đủ thông tin tối thiểu (music id, chart, rank) → trả null (đếm vào "unmapped").
/// </summary>
internal static class KhadinakbarMapper
{
    public static SoundChartRow? Map(JsonElement item)
    {
        var musicId = Str(item, "clipId", "musicId", "music_id", "soundId", "id");
        var chart = ParseChart(Str(item, "chart", "chartType", "chartName"));
        var rank = Int(item, "chartRank", "rank", "position");
        if (musicId is null || chart is null || rank is null) return null;

        return new SoundChartRow(
            MusicId: musicId,
            Chart: chart.Value,
            Rank: rank.Value,
            PrevRank: Int(item, "chartPrevRank", "prevRank", "previousRank"),
            RankChange: Int(item, "chartRankChange", "rankChange"),
            IsNew: Bool(item, "chartIsNew", "isNew") ?? false,
            UsageCount: Long(item, "userCount", "usageCount", "videoCount"),
            UsageGain: Long(item, "chartUsageGain", "usageGain"),
            Title: Str(item, "title", "name", "musicName"),
            AuthorName: Str(item, "author", "authorName", "artist"),
            IsOriginal: Bool(item, "isOriginal", "original"),
            IsCommerceMusic: Bool(item, "isCommerceMusic", "commerceMusic"),
            HasCommerceRight: Bool(item, "hasCommerceRight", "commerceRight"),
            DurationS: Int(item, "durationSeconds", "duration"),
            CoverUrl: Str(item, "coverUrl", "cover", "coverLarge"),
            SpotifyId: Str(item, "spotifyId", "spotify.id", "spotifyTrackId"),
            AppleId: Str(item, "appleMusicId", "appleId", "apple.id"));
    }

    /// <summary>"top50", "Top 50", "TOP_50" → Top50; "viral50", "Viral 50" → Viral50.</summary>
    internal static SoundChart? ParseChart(string? raw)
    {
        if (raw is null) return null;
        var s = raw.ToLowerInvariant();
        if (s.Contains("viral")) return SoundChart.Viral50;
        if (s.Contains("top")) return SoundChart.Top50;
        return null;
    }
}
