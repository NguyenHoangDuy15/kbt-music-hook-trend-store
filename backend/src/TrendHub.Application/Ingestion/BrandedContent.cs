namespace TrendHub.Application.Ingestion;

/// <summary>
/// Nhận diện video có dấu hiệu NỘI DUNG THƯƠNG MẠI / HỢP TÁC THƯƠNG HIỆU.
/// Lý do cần: cờ isAd của vendor chỉ bắt quảng cáo trả tiền. Video hợp tác như "#jcppartner"
/// (JCPenney) vẫn có isAd=false (thấy trong file mẫu thật 11/12/2026).
/// Đây là heuristic: gắn CỜ để lọc/so sánh, không xóa video.
/// </summary>
public static class BrandedContent
{
    // Hashtag khớp CHÍNH XÁC (đã chữ thường, bỏ dấu #)
    private static readonly HashSet<string> ExactTags =
    [
        "ad", "ads", "advert", "sponsored", "sponsor", "paidpartnership", "partner", "brandpartner",
        "gifted", "collab", "ambassador", "tiktokshop", "tiktokmademebuyit", "affiliate", "promo",
    ];

    // Hashtag KẾT THÚC bằng các đuôi này: "jcppartner", "amazonpartner", "nikeambassador", "xyzsponsored"
    // ("ad" KHÔNG nằm ở đây: đuôi "ad" bắt nhầm "salad", "dad" → "ad" chỉ khớp chính xác ở trên.)
    private static readonly string[] TagSuffixes = ["partner", "ambassador", "sponsored"];

    // Hashtag BẮT ĐẦU bằng các tiền tố này: "tiktokshopholidayhaul", "tiktokshopblackfriday"
    // (thấy ở hạng 1 bảng hashtag trend Creative Center 11/12/2026 — là hashtag bán hàng, không phải trend).
    private static readonly string[] TagPrefixes = ["tiktokshop"];

    // Tên nhạc TikTok tự gán cho nhạc của bài quảng bá
    private static readonly string[] PromotedMusicTitles = ["promoted music"];

    public static bool Detect(IReadOnlyList<string> hashtags, string? musicTitle)
    {
        if (musicTitle is { } t && PromotedMusicTitles.Contains(t.Trim().ToLowerInvariant())) return true;

        foreach (var raw in hashtags)
        {
            var tag = NormalizeTag(raw);
            if (tag.Length == 0) continue;
            if (ExactTags.Contains(tag)) return true;
            foreach (var prefix in TagPrefixes)
                if (tag.StartsWith(prefix, StringComparison.Ordinal)) return true;
            // Cần ít nhất 2 ký tự tên brand trước đuôi: "jcppartner" khớp, "partner" đã khớp chính xác ở trên.
            foreach (var suffix in TagSuffixes)
                if (tag.Length >= suffix.Length + 2 && tag.EndsWith(suffix, StringComparison.Ordinal))
                    return true;
        }
        return false;
    }

    /// <summary>Chữ thường, bỏ dấu # và khoảng trắng hai đầu.</summary>
    public static string NormalizeTag(string tag) => tag.Trim().TrimStart('#').ToLowerInvariant();
}
