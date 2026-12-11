using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Ingestion;

namespace TrendHub.Infrastructure.Apify.Videos;

/// <summary>
/// Adapter nguồn video: actor Apify "nextgensda/tiktok-scraper".
/// Trang actor: https://apify.com/nextgensda/tiktok-scraper — giá $0.18 / 1,000 dòng video.
/// Gom MỌI kênh (từ khóa, hashtag, sound, feed) vào MỘT run → chỉ trả phí khởi chạy 1 lần.
/// </summary>
public sealed class NextgensdaVideoSource(ApifyClient apify, IOptions<ApifyOptions> options,
    ILogger<NextgensdaVideoSource> log) : IVideoSource
{
    private VideoActorOptions O => options.Value.VideoActor;

    public string Name => "nextgensda";
    public string Actor => O.ActorId;

    public decimal EstimateCostUsd(int maxItems) =>
        Math.Round(maxItems * O.PricePer1000Usd / 1000m + O.StartFeeUsd, 4);

    /// <summary>
    /// Trần gửi Apify = ước tính × 1.5, nhưng không thấp hơn mức tối thiểu actor đòi ($0.50).
    /// Khi trần bị đẩy lên mức tối thiểu, giới hạn chi phí THẬT là maxItems (giá tính theo dòng).
    /// </summary>
    public decimal ChargeCapUsd(decimal estimateUsd) => Math.Max(O.MinChargeCapUsd, Math.Round(estimateUsd * 1.5m, 2));

    /// <summary>Dựng input actor từ kế hoạch tuần rồi bắt đầu run (trần tiền + trần số dòng).</summary>
    public async Task<string> StartAsync(VideoCollectQuery q, CancellationToken ct)
    {
        // Tên trường lấy từ input schema thật của actor (đọc qua API ngày 11/12/2026).
        var input = new Dictionary<string, object?>
        {
            ["region"] = O.Region,
            ["outputFormat"] = "native",
            ["postedWithinDays"] = q.PostedWithinDays,   // chỉ có tác dụng với "searches"
            ["sortBy"] = O.SortBy,
            ["searchVariants"] = O.SearchVariants,
            ["maxItemsPerSearch"] = q.ItemsPerSearch,     // áp cho cả từ khóa lẫn hashtag
            ["maxItemsPerSound"] = q.ItemsPerSound,
            ["feedItems"] = q.FeedItems,
            ["maxItems"] = q.MaxItems,
        };
        if (q.Searches.Count > 0) input["searches"] = q.Searches;
        if (q.Hashtags.Count > 0) input["hashtags"] = q.Hashtags;
        if (q.Sounds.Count > 0) input["sounds"] = q.Sounds;

        var started = await apify.StartRunAsync(Actor, input, q.MaxChargeUsd, q.MaxItems, ct);
        return started.Id;
    }

    /// <summary>
    /// Chờ run xong (tối đa VideoActor.RunTimeoutMinutes) → tải dataset → tách dòng video / dòng khác → map.
    /// Gọi được cho run ĐÃ xong từ trước (nhập lại): khi đó trả kết quả ngay, không tốn tiền.
    /// </summary>
    public async Task<SourceRunResult<VideoRow>> CollectAsync(string vendorRunId, CancellationToken ct)
    {
        var run = await apify.WaitForFinishAsync(vendorRunId, ct, timeout: TimeSpan.FromMinutes(O.RunTimeoutMinutes));

        var raw = new List<string>();
        var rows = new List<VideoRow>();
        int unmapped = 0, nonVideo = 0;
        if (run.DefaultDatasetId is { } ds)
        {
            foreach (var item in await apify.GetDatasetItemsAsync(ds, ct))
            {
                raw.Add(item.GetRawText());
                if (!NextgensdaMapper.IsVideo(item)) { nonVideo++; continue; }   // dòng "sound"/"profile": chỉ giữ raw
                if (NextgensdaMapper.Map(item) is { } row) rows.Add(row);
                else unmapped++;
            }
        }
        log.LogInformation("nextgensda run {RunId}: {Videos} video, {Other} dòng khác loại, {Unmapped} không map được",
            run.Id, rows.Count, nonVideo, unmapped);

        return new SourceRunResult<VideoRow>(run.Id, run.DefaultDatasetId, run.Status,
            run.UsageTotalUsd ?? 0m, raw, rows, unmapped);
    }
}
