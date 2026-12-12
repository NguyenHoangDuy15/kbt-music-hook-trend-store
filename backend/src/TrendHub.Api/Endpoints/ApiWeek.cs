using Microsoft.EntityFrameworkCore;
using TrendHub.Infrastructure.Persistence;

// Dùng chung bởi VideoEndpoints, HashtagEndpoints, StatsEndpoints (ResolveAsync) và SoundEndpoints (ResolveHotAsync).
namespace TrendHub.Api.Endpoints;

/// <summary>Chọn tuần mặc định cho API: tuần MỚI NHẤT đã có điểm (không phải "tuần hiện tại" có thể chưa chạy).</summary>
internal static class ApiWeek
{
    public static async Task<DateOnly?> ResolveAsync(TrendHubDbContext db, DateOnly? week, CancellationToken ct) =>
        week ?? await db.VideoScores.MaxAsync(s => (DateOnly?)s.Week, ct);

    /// <summary>Như trên nhưng theo bảng nhạc hot (có thể lệch tuần với điểm video khi job nhạc hot chưa chạy).</summary>
    public static async Task<DateOnly?> ResolveHotAsync(TrendHubDbContext db, DateOnly? week, CancellationToken ct) =>
        week ?? await db.WeeklyHotSounds.MaxAsync(s => (DateOnly?)s.Week, ct);
}
