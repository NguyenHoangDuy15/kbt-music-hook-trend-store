namespace TrendHub.Application.Ingestion;

/// <summary>
/// Một hashtag đang trend ở dạng NỘI BỘ (không phụ thuộc vendor).
/// Nguồn hôm nay: TikTok Creative Center qua actor khadinakbar. Sau này có thể là Discovery API.
/// </summary>
/// <param name="Name">Tên hashtag đã chuẩn hóa: chữ thường, không có dấu '#'.</param>
/// <param name="Rank">Thứ hạng gốc trên Creative Center (1 = hot nhất).</param>
/// <param name="Stage">Giai đoạn trend do TikTok tính: "rising" (đang lên), "peaking" (đỉnh), "fading" (đang giảm).</param>
/// <param name="PostCount">Số video đã đăng với hashtag trong khung thời gian.</param>
/// <param name="VideoViews">Tổng lượt xem các video đó.</param>
/// <param name="IsPromoted">true = hashtag được nhãn hàng trả tiền quảng bá → không dùng làm seed.</param>
/// <param name="Industry">Ngành TikTok gắn cho hashtag (vd "Entertainment"), có thể null.</param>
public sealed record HashtagTrendRow(
    string Name,
    int Rank,
    string? Stage,
    long? PostCount,
    long? VideoViews,
    bool? IsPromoted,
    string? Industry);

/// <summary>Yêu cầu lấy hashtag trend.</summary>
/// <param name="MaxHashtags">Số hashtag tối đa (actor tính tiền theo từng hashtag).</param>
/// <param name="MaxChargeUsd">Trần chi phí gửi cho Apify.</param>
public sealed record HashtagTrendQuery(int MaxHashtags, decimal MaxChargeUsd);

/// <summary>
/// Cổng vào cho mọi nguồn SEED tự động (adapter pattern, giống <see cref="ISoundChartSource"/>).
/// Đổi sang nguồn khác = viết 1 class mới hiện thực interface này, không sửa service/job.
/// </summary>
public interface ISeedSource
{
    /// <summary>Tên nguồn ghi vào raw.vendor_payload, vd "khadinakbar-hashtags".</summary>
    string Name { get; }
    /// <summary>Actor Apify cụ thể, vd "khadinakbar~tiktok-trending-hashtags-scraper".</summary>
    string Actor { get; }
    /// <summary>Ước tính chi phí để BudgetGuard quyết định TRƯỚC khi tiêu tiền.</summary>
    decimal EstimateCostUsd(int maxHashtags);
    Task<SourceRunResult<HashtagTrendRow>> FetchAsync(HashtagTrendQuery query, CancellationToken ct);
}

/// <summary>
/// Chọn và xếp lại hashtag trend thành danh sách seed — HÀM THUẦN (không DB/HTTP) nên test rất nhanh.
///
/// Luật:
///   1. Bỏ hashtag được quảng bá (IsPromoted) và hashtag thương mại (#ad, #tiktokshop… xem BrandedContent):
///      tìm theo chúng chỉ ra video quảng cáo, không phải trend tự nhiên.
///   2. Bỏ trùng tên (cùng hashtag có thể xuất hiện ở nhiều ngành).
///   3. Xếp: "rising" trước, rồi "peaking", rồi không rõ, cuối cùng "fading"; cùng giai đoạn thì theo hạng gốc.
///      Lý do: muốn bắt trend SỚM. Hashtag "fading" (vd #spotifywrapped sau 1 tuần) vẫn giữ nhưng xếp sau,
///      nên khi planner chỉ lấy 20/30 seed thì chúng bị bỏ trước.
///   4. Gán lại hạng 1..n theo thứ tự mới (cột seed.rank). Planner đọc cột này để chọn seed.
/// </summary>
public static class HashtagTrendSelector
{
    public static IReadOnlyList<(HashtagTrendRow Row, int SeedRank)> Select(IEnumerable<HashtagTrendRow> rows, int max)
    {
        return rows
            .Where(r => r.IsPromoted != true)
            .Where(r => r.Name.Length > 0 && !BrandedContent.Detect([r.Name], null))
            .GroupBy(r => r.Name)
            .Select(g => g.OrderBy(r => r.Rank).First())
            .OrderBy(r => StagePriority(r.Stage))
            .ThenBy(r => r.Rank)
            .Take(max)
            .Select((r, i) => (r, i + 1))
            .ToList();
    }

    /// <summary>Số nhỏ = ưu tiên cao.</summary>
    public static int StagePriority(string? stage) => stage?.ToLowerInvariant() switch
    {
        "rising" => 0,
        "peaking" => 1,
        "fading" => 3,
        _ => 2,
    };
}
