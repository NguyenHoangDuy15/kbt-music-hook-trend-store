using System.Text.Json;
using TrendHub.Application.Ingestion;
using static TrendHub.Infrastructure.Json.JsonRead;

namespace TrendHub.Infrastructure.Apify.Hashtags;

/// <summary>
/// Đổi 1 item output của actor khadinakbar/tiktok-trending-hashtags-scraper → HashtagTrendRow nội bộ.
/// Tên trường lấy từ lần chạy mẫu THẬT 11/12/2026 (run 5XADWt7vscvbhfhmR):
///   hashtag_name, rank, trend_stage, post_count, video_views, is_promoted, industry_name, hashtag_industries[].
/// Mỗi trường có thêm tên dự phòng (camelCase) phòng khi actor đổi định dạng.
/// Thiếu tên hoặc hạng → null (đếm vào "unmapped", JSON gốc vẫn nằm trong raw.vendor_payload).
/// </summary>
internal static class KhadinakbarHashtagMapper
{
    public static HashtagTrendRow? Map(JsonElement item)
    {
        var name = Str(item, "hashtag_name", "hashtagName", "hashtag", "name");
        var rank = Int(item, "rank", "position");
        if (name is null || rank is null) return null;
        var normalized = BrandedContent.NormalizeTag(name);
        if (normalized.Length == 0) return null;

        return new HashtagTrendRow(
            Name: normalized,
            Rank: rank.Value,
            Stage: Str(item, "trend_stage", "trendStage")?.ToLowerInvariant(),
            PostCount: Long(item, "post_count", "postCount", "posts"),
            VideoViews: Long(item, "video_views", "videoViews", "views"),
            IsPromoted: Bool(item, "is_promoted", "isPromoted"),
            Industry: FirstIndustry(item));
    }

    /// <summary>
    /// "industry_name" là DANH SÁCH đang đọc (vd "All Industries"), không phải ngành của hashtag.
    /// Ngành thật nằm ở mảng "hashtag_industries" → lấy phần tử đầu.
    /// </summary>
    private static string? FirstIndustry(JsonElement item)
    {
        if (item.TryGetProperty("hashtag_industries", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var x in arr.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String && x.GetString() is { Length: > 0 } s) return s;
        return null;
    }
}
