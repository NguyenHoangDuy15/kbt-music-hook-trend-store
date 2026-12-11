using System.ComponentModel;
using Hangfire;
using Microsoft.Extensions.Logging;
using TrendHub.Domain;

namespace TrendHub.Infrastructure.Jobs;

/// <summary>
/// "Nhạc trưởng" chạy mỗi thứ 2: xếp các job thành CHUỖI bằng continuation của Hangfire
/// (job sau chỉ chạy khi job trước thành công).
/// Bước 4: hashtag trend → nhạc → video.
///   - Hashtag trend (Creative Center) thành seed TỪ KHÓA cho video.
///   - Chart nhạc thành seed NHẠC HOT cho video.
///   - Video chạy cuối vì cần cả hai loại seed mới nhất.
/// Bước 5–8 sẽ nối thêm: → Score → HotSound → ...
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
        var hashtags = jobs.Enqueue<HashtagTrendJob>(j =>
            j.RunAsync(IngestTrigger.Weekly, "schedule", CancellationToken.None));
        // OnAnyFinishedState: lấy hashtag LỖI cũng không chặn cả tuần — job video vẫn chạy với seed tuần trước.
        var sounds = jobs.ContinueJobWith<SoundChartJob>(hashtags, j =>
            j.RunAsync(IngestTrigger.Weekly, false, "schedule", CancellationToken.None),
            JobContinuationOptions.OnAnyFinishedState);
        // ContinueJobWith: job video CHỈ chạy khi job nhạc thành công (job nhạc bị Skipped vì ngân sách
        // vẫn tính là thành công → video vẫn chạy, dùng nhạc hot của lần trước).
        var videos = jobs.ContinueJobWith<VideoCollectJob>(sounds, j =>
            j.RunWeeklyAsync(IngestTrigger.Weekly, "schedule", CancellationToken.None));
        // Bước 5 sẽ thêm: var score = jobs.ContinueJobWith<ScoreJob>(videos, ...);
        log.LogInformation("Đã xếp chuỗi hằng tuần: hashtag {Hashtags} → nhạc {Sounds} → video {Videos}",
            hashtags, sounds, videos);
    }
}
