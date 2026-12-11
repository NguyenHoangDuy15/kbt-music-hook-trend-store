using System.ComponentModel;
using Hangfire;
using TrendHub.Application.Analytics;
using TrendHub.Infrastructure.Analytics;

namespace TrendHub.Infrastructure.Jobs;

// Ba job phân tích của Bước 5. Đều KHÔNG tốn tiền Apify (chỉ đọc/ghi Postgres) và chạy lại an toàn
// (xóa rồi tính lại cả tuần) → cho phép Hangfire retry mặc định khi lỗi tạm thời (vd mất kết nối DB).
// week = null → tuần hiện tại (giờ New York).

/// <summary>Chấm điểm video của tuần → analytics.video_score_weekly.</summary>
public sealed class ScoreJob(VideoScoreService scores, TimeProvider clock)
{
    [DisableConcurrentExecution(timeoutInSeconds: 10 * 60)]
    [DisplayName("Chấm điểm video tuần {0}")]
    public Task<VideoScoreSummary> RunAsync(DateOnly? week, CancellationToken ct) =>
        scores.ComputeAsync(week ?? TrendWeek.Of(clock.GetUtcNow()), ct);
}

/// <summary>150 nhạc hot của tuần → analytics.weekly_hot_sound. Chạy sau ScoreJob.</summary>
public sealed class WeeklyHotSoundJob(HotSoundService hot, TimeProvider clock)
{
    [DisableConcurrentExecution(timeoutInSeconds: 10 * 60)]
    [DisplayName("150 nhạc hot tuần {0}")]
    public Task<HotSoundSummary> RunAsync(DateOnly? week, CancellationToken ct) =>
        hot.ComputeAsync(week ?? TrendWeek.Of(clock.GetUtcNow()), ct);
}

/// <summary>Seed snowball từ hashtag của video điểm cao → dùng cho tuần SAU. Chạy sau ScoreJob.</summary>
public sealed class SeedRefreshJob(SnowballSeedService snowball, TimeProvider clock)
{
    [DisableConcurrentExecution(timeoutInSeconds: 10 * 60)]
    [DisplayName("Seed snowball tuần {0}")]
    public Task<SnowballSummary> RunAsync(DateOnly? week, CancellationToken ct) =>
        snowball.RunAsync(week ?? TrendWeek.Of(clock.GetUtcNow()), ct);
}
