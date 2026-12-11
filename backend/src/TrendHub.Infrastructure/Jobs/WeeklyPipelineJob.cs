using System.ComponentModel;
using Hangfire;
using Microsoft.Extensions.Logging;
using TrendHub.Domain;

namespace TrendHub.Infrastructure.Jobs;

/// <summary>
/// "Nhạc trưởng" chạy mỗi thứ 2: xếp các job thành CHUỖI bằng continuation của Hangfire
/// (job sau chỉ chạy khi job trước thành công).
/// Bước 3: chỉ có lấy nhạc. Bước 4–8 sẽ nối thêm: → SeedRefresh → VideoCollect → Score → HotSound → ...
/// </summary>
public sealed class WeeklyPipelineJob(IBackgroundJobClient jobs, ILogger<WeeklyPipelineJob> log)
{
    public const string RecurringId = "weekly-pipeline";
    /// <summary>Thứ 2, 07:00 giờ New York (giờ US Eastern).</summary>
    public const string Cron = "0 7 * * 1";

    [AutomaticRetry(Attempts = 0)]
    [DisplayName("Chuỗi hằng tuần")]
    public void Run()
    {
        var sounds = jobs.Enqueue<SoundChartJob>(j =>
            j.RunAsync(IngestTrigger.Weekly, false, "schedule", CancellationToken.None));
        // Bước 4 sẽ thêm, ví dụ:
        // var seeds  = jobs.ContinueJobWith<SeedRefreshJob>(sounds, j => j.RunAsync(CancellationToken.None));
        // var videos = jobs.ContinueJobWith<VideoCollectJob>(seeds, j => j.RunAsync(...));
        log.LogInformation("Đã xếp chuỗi hằng tuần, job đầu tiên: {JobId}", sounds);
    }
}
