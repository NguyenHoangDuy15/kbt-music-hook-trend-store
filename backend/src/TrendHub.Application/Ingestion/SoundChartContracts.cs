using TrendHub.Domain;

namespace TrendHub.Application.Ingestion;

/// <summary>
/// Một dòng bảng xếp hạng nhạc ở dạng NỘI BỘ — không phụ thuộc vendor nào.
/// Mọi nguồn nhạc (khadinakbar hôm nay, memo23 / Discovery API sau này) đều phải đổi output về record này.
/// </summary>
public sealed record SoundChartRow(
    string MusicId,
    SoundChart Chart,
    int Rank,
    int? PrevRank,
    int? RankChange,
    bool IsNew,
    long? UsageCount,
    long? UsageGain,
    string? Title,
    string? AuthorName,
    bool? IsOriginal,
    bool? IsCommerceMusic,
    bool? HasCommerceRight,
    int? DurationS,
    string? CoverUrl,
    string? SpotifyId,
    string? AppleId);

/// <summary>Yêu cầu lấy chart.</summary>
/// <param name="OnlyNew">true = chỉ lấy bài chưa từng thấy (nút "Lấy thêm nhạc hot mới").</param>
/// <param name="MaxChargeUsd">Trần chi phí gửi kèm cho vendor (Apify tự dừng khi chạm).</param>
public sealed record SoundChartQuery(bool OnlyNew, decimal MaxChargeUsd);

/// <summary>Kết quả 1 lần gọi nguồn: item gốc (để lưu raw) + item đã map + chi phí thật.</summary>
public sealed record SourceRunResult<T>(
    string VendorRunId,
    string? DatasetId,
    string Status,
    decimal CostUsd,
    IReadOnlyList<string> RawItemsJson,
    IReadOnlyList<T> Items,
    int UnmappedCount);

/// <summary>Cổng vào cho mọi nguồn bảng xếp hạng nhạc (adapter pattern).</summary>
public interface ISoundChartSource
{
    /// <summary>Tên nguồn ghi vào DB, vd "khadinakbar".</summary>
    string Name { get; }
    /// <summary>Actor/endpoint cụ thể, vd "khadinakbar~tiktok-sound-scraper".</summary>
    string Actor { get; }
    /// <summary>Ước tính chi phí 1 lần gọi (USD) — để BudgetGuard quyết định trước khi tiêu tiền.</summary>
    decimal EstimateCostUsd(bool onlyNew);
    Task<SourceRunResult<SoundChartRow>> FetchAsync(SoundChartQuery query, CancellationToken ct);
}
