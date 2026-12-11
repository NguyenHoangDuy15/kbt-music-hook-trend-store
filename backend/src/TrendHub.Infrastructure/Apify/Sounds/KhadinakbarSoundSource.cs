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

    /// <summary>
    /// Gọi actor RIÊNG cho từng chart rồi gộp kết quả. Lý do (thấy ở lần chạy thật đầu tiên):
    /// trong 1 run, actor bỏ trùng theo bài hát, nên bài có mặt ở cả Top 50 lẫn Viral 50 chỉ trả 1 lần
    /// (gắn nhãn Top 50) và ta mất thứ hạng Viral 50 của nó. Mỗi run thêm chỉ tốn phí khởi chạy ~$0.00005.
    /// </summary>
    public async Task<SourceRunResult<SoundChartRow>> FetchAsync(SoundChartQuery query, CancellationToken ct)
    {
        var charts = Actor_.EffectiveCharts;
        // maxSounds mặc định của actor = 25 (tối đa 100): thiếu trường này actor dừng sau 25 bài.
        var perChart = Math.Clamp((int)Math.Ceiling(Actor_.ExpectedRowsFull / (double)charts.Length), 1, 100);
        var capPerRun = Math.Round(query.MaxChargeUsd / charts.Length, 2);

        var runIds = new List<string>();
        var datasetIds = new List<string>();
        var status = "SUCCEEDED";
        var cost = 0m;
        var raw = new List<string>();
        var rows = new List<SoundChartRow>();
        var unmapped = 0;

        foreach (var chart in charts)
        {
            // Input actor (xem tab "Input" trên trang actor để biết đủ các trường).
            var input = new Dictionary<string, object?>
            {
                ["trendingCharts"] = new[] { chart },
                ["region"] = Actor_.Region,
                ["outputMode"] = "sounds",       // chỉ lấy sound, không lấy video kèm theo (rẻ hơn)
                ["chartHistory"] = true,         // thêm chartPrevRank / chartRankChange / chartIsNew
                ["maxVideosPerSound"] = 0,
                ["maxSounds"] = perChart,
            };
            if (query.OnlyNew) input["onlyNewSounds"] = true;   // chỉ trả bài chưa từng thấy

            var started = await apify.StartRunAsync(Actor, input, capPerRun,
                maxItems: query.OnlyNew ? null : perChart + 10, ct);
            var run = await apify.WaitForFinishAsync(started.Id, ct);

            runIds.Add(run.Id);
            var before = raw.Count;
            if (run.DefaultDatasetId is { } ds)
            {
                datasetIds.Add(ds);
                foreach (var item in await apify.GetDatasetItemsAsync(ds, ct))
                {
                    raw.Add(item.GetRawText());
                    if (KhadinakbarMapper.Map(item) is { } row) rows.Add(row);
                    else unmapped++;
                }
            }
            cost += run.UsageTotalUsd ?? 0m;
            if (run.Status != "SUCCEEDED" && status == "SUCCEEDED") status = run.Status;
            log.LogInformation("Chart {Chart}: run {RunId} {Status}, {Count} item, ${Cost:0.0000}",
                chart, run.Id, run.Status, raw.Count - before, run.UsageTotalUsd ?? 0m);
        }
        if (unmapped > 0)
            log.LogWarning("{Unmapped}/{Total} item không map được — mở raw.vendor_payload để xem tên trường thật",
                unmapped, raw.Count);

        return new SourceRunResult<SoundChartRow>(string.Join(",", runIds),
            datasetIds.Count > 0 ? string.Join(",", datasetIds) : null, status, cost, raw, rows, unmapped);
    }
}
