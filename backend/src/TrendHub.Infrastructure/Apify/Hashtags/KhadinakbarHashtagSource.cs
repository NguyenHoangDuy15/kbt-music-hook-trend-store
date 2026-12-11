using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Ingestion;

namespace TrendHub.Infrastructure.Apify.Hashtags;

/// <summary>
/// Adapter nguồn seed: actor Apify "khadinakbar/tiktok-trending-hashtags-scraper".
/// Actor đọc bảng "Trending hashtags" của TikTok Creative Center, đúng bảng trước đây phải chép tay:
/// https://ads.tiktok.com/business/creativecenter/inspiration/popular/hashtag/pc/en
/// Trang actor: https://apify.com/khadinakbar/tiktok-trending-hashtags-scraper
///
/// Vì sao cần fullRankings=true: trang công khai chỉ hiện 3 hashtag/danh sách nếu không đăng nhập.
/// fullRankings bảo actor trả bảng xếp hạng đầy đủ (tối đa 100). Nếu không lấy được, actor tự dừng
/// TRƯỚC khi tính tiền (theo mô tả actor).
/// </summary>
public sealed class KhadinakbarHashtagSource(ApifyClient apify, IOptions<ApifyOptions> options,
    ILogger<KhadinakbarHashtagSource> log) : ISeedSource
{
    private HashtagActorOptions O => options.Value.HashtagActor;

    public string Name => "khadinakbar-hashtags";
    public string Actor => O.ActorId;

    /// <summary>Số hashtag × giá/1,000 + phí khởi chạy. 30 hashtag ≈ $0.07.</summary>
    public decimal EstimateCostUsd(int maxHashtags) =>
        Math.Round(maxHashtags * O.PricePer1000Usd / 1000m + O.StartFeeUsd, 4);

    public async Task<SourceRunResult<HashtagTrendRow>> FetchAsync(HashtagTrendQuery query, CancellationToken ct)
    {
        // Input actor (tên trường lấy từ input schema của actor, xem tab "Input" trên trang actor)
        var input = new Dictionary<string, object?>
        {
            ["country"] = O.Country,                         // "US"
            ["timePeriod"] = O.PeriodDays.ToString(),        // "7" = 7 ngày gần nhất (actor nhận chuỗi)
            ["fullRankings"] = true,                         // bảng đầy đủ, không phải 3 hashtag công khai
            ["maxResults"] = query.MaxHashtags,              // actor dừng sau N hashtag
        };

        // maxItems: Apify cũng tự dừng khi dataset đủ N dòng → chặn 2 lớp, không bao giờ trả tiền quá N dòng
        var started = await apify.StartRunAsync(Actor, input, query.MaxChargeUsd, maxItems: query.MaxHashtags, ct);
        var run = await apify.WaitForFinishAsync(started.Id, ct);

        var raw = new List<string>();
        var rows = new List<HashtagTrendRow>();
        var unmapped = 0;
        if (run.DefaultDatasetId is { } ds)
            foreach (var item in await apify.GetDatasetItemsAsync(ds, ct))
            {
                raw.Add(item.GetRawText());                  // giữ nguyên văn → lưu raw.vendor_payload
                if (KhadinakbarHashtagMapper.Map(item) is { } row) rows.Add(row);
                else unmapped++;
            }

        log.LogInformation("Hashtag trend: run {RunId} {Status}, {Count} hashtag, ${Cost:0.0000}",
            run.Id, run.Status, rows.Count, run.UsageTotalUsd ?? 0m);
        return new SourceRunResult<HashtagTrendRow>(run.Id, run.DefaultDatasetId, run.Status,
            run.UsageTotalUsd ?? 0m, raw, rows, unmapped);
    }
}
