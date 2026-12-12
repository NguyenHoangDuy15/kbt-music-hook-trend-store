using System.ComponentModel;
using Hangfire;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Domain;
using TrendHub.Infrastructure.Apify;

namespace TrendHub.Infrastructure.Jobs;

/// <summary>
/// "Nhạc trưởng" chạy mỗi thứ 2: xếp các job thành CHUỖI bằng continuation của Hangfire
/// (job sau chỉ chạy khi job trước thành công).
/// Chuỗi: hashtag trend → nhạc → video → (ảnh bìa | điểm → (150 nhạc hot, seed snowball)).
///   - Hashtag trend (Creative Center) thành seed TỪ KHÓA cho video.
///   - Chart nhạc thành seed NHẠC HOT cho video.
///   - Video chạy cuối vì cần cả hai loại seed mới nhất.
///   - Điểm chạy cả khi job video lỗi (OnAnyFinishedState): vẫn chấm được video đã có trong tuần.
///   - Nhạc hot và snowball cùng nối sau điểm, chạy song song (không phụ thuộc nhau).
///   - Ảnh bìa (Bước 6) nối sau video, song song với điểm: link ảnh TikTok hết hạn sau vài ngày.
///   - Bước 7: điểm → tải MP4 top 10% (cần hạng tuần) → ffmpeg + Whisper → AI phân loại hook (nếu đã cắm).
///     Tải ngay sau điểm vì link MP4 hết hạn nhanh.
///   - Bước 8: phân loại hook → dựng từ điển style (gom cụm + AI viết mục mới).
/// Khi tắt video (Apify:VideoActor:Enabled = false): chỉ hashtag → nhạc → 150 nhạc hot (xếp theo chart).
/// </summary>
public sealed class WeeklyPipelineJob(IBackgroundJobClient jobs, IOptions<ApifyOptions> apify, ILogger<WeeklyPipelineJob> log)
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
        if (!apify.Value.VideoActor.Enabled)
        {
            // Không lấy video → không chấm điểm / ảnh bìa / MP4 / hook / từ điển / snowball (đều cần video mới).
            // Nhạc hot vẫn tính được từ chart (phần "số video dùng bài" chỉ còn video cũ trong tuần, nếu có).
            var hotOnly = jobs.ContinueJobWith<WeeklyHotSoundJob>(sounds, j => j.RunAsync(null, CancellationToken.None),
                JobContinuationOptions.OnAnyFinishedState);
            log.LogInformation("Đã xếp chuỗi hằng tuần (TẮT video): hashtag {Hashtags} → nhạc {Sounds} → nhạc hot {Hot}",
                hashtags, sounds, hotOnly);
            return;
        }
        // ContinueJobWith: job video CHỈ chạy khi job nhạc thành công (job nhạc bị Skipped vì ngân sách
        // vẫn tính là thành công → video vẫn chạy, dùng nhạc hot của lần trước).
        var videos = jobs.ContinueJobWith<VideoCollectJob>(sounds, j =>
            j.RunWeeklyAsync(IngestTrigger.Weekly, "schedule", CancellationToken.None));
        // week = null → mỗi job tự tính "tuần hiện tại" LÚC CHẠY (giờ New York)
        var score = jobs.ContinueJobWith<ScoreJob>(videos, j => j.RunAsync(null, CancellationToken.None),
            JobContinuationOptions.OnAnyFinishedState);
        var covers = jobs.ContinueJobWith<CoverCopyJob>(videos, j => j.RunAsync(CancellationToken.None),
            JobContinuationOptions.OnAnyFinishedState);
        var hot = jobs.ContinueJobWith<WeeklyHotSoundJob>(score, j => j.RunAsync(null, CancellationToken.None));
        var seeds = jobs.ContinueJobWith<SeedRefreshJob>(score, j => j.RunAsync(null, CancellationToken.None));
        var analysis = AnalysisChain.Enqueue(jobs, score);
        // Bước 8: phân loại xong → dựng lại từ điển (chỉ mục có ví dụ mới mới gọi AI viết)
        var dictionary = jobs.ContinueJobWith<DictionaryJob>(analysis.Analyze, j => j.RunAsync(false, CancellationToken.None),
            JobContinuationOptions.OnAnyFinishedState);
        log.LogInformation(
            "Đã xếp chuỗi hằng tuần: hashtag {Hashtags} → nhạc {Sounds} → video {Videos} → điểm {Score} → nhạc hot {Hot} + snowball {Seeds} + MP4 {Download} → cắt {Prepare} → hook {Analyze} → từ điển {Dictionary}; ảnh bìa {Covers}",
            hashtags, sounds, videos, score, hot, seeds, analysis.Download, analysis.Prepare, analysis.Analyze, dictionary, covers);
    }
}
