using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Ingestion;

namespace TrendHub.Infrastructure.Apify.Sounds;

/// <summary>
/// Adapter nguồn nhạc: actor Apify "khadinakbar/tiktok-sound-scraper" → Top 50 + Viral 50 TikTok US.
/// Trang actor: https://apify.com/khadinakbar/tiktok-sound-scraper
/// Muốn đổi sang actor khác (vd memo23) → viết 1 class mới hiện thực ISoundChartSource, không sửa chỗ khác.
/// </summary>
public sealed class KhadinakbarSoundSource(ApifyClient apify, IOptions<ApifyOptions> options,
    ILogger<KhadinakbarSoundSource> log) : ISoundChartSource
{
    private SoundActorOptions Actor_ => options.Value.SoundActor;

    public string Name => "khadinakbar";
    public string Actor => Actor_.ActorId;

    public decimal EstimateCostUsd(bool onlyNew)
    {
        var rows = onlyNew ? Actor_.ExpectedRowsOnlyNew : Actor_.ExpectedRowsFull;
        return Math.Round(rows * Actor_.PricePer1000Usd / 1000m + 0.01m, 4);   // +$0.01 phí khởi chạy/làm tròn
    }

    public async Task<SourceRunResult<SoundChartRow>> FetchAsync(SoundChartQuery query, CancellationToken ct)
    {
        // Input actor (xem tab "Input" trên trang actor để biết đủ các trường).
        var input = new Dictionary<string, object?>
        {
            ["trendingCharts"] = Actor_.Charts,
            ["region"] = Actor_.Region,
            ["outputMode"] = "sounds",           // chỉ lấy sound, không lấy video kèm theo (rẻ hơn)
            ["chartHistory"] = true,             // thêm chartPrevRank / chartRankChange / chartIsNew
            ["maxVideosPerSound"] = 0,
        };
        if (query.OnlyNew) input["onlyNewSounds"] = true;   // chỉ trả bài chưa từng thấy

        var started = await apify.StartRunAsync(Actor, input, query.MaxChargeUsd,
            maxItems: query.OnlyNew ? null : Actor_.ExpectedRowsFull + 20, ct);
        var run = await apify.WaitForFinishAsync(started.Id, ct);

        var raw = new List<string>();
        var rows = new List<SoundChartRow>();
        var unmapped = 0;
        if (run.DefaultDatasetId is { } ds)
        {
            foreach (var item in await apify.GetDatasetItemsAsync(ds, ct))
            {
                raw.Add(item.GetRawText());
                if (KhadinakbarMapper.Map(item) is { } row) rows.Add(row);
                else unmapped++;
            }
        }
        if (unmapped > 0)
            log.LogWarning("{Unmapped}/{Total} item không map được — mở raw.vendor_payload để xem tên trường thật",
                unmapped, raw.Count);

        return new SourceRunResult<SoundChartRow>(run.Id, run.DefaultDatasetId, run.Status,
            run.UsageTotalUsd ?? 0m, raw, rows, unmapped);
    }
}
