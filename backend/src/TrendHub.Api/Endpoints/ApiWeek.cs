using Microsoft.EntityFrameworkCore;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Api.Endpoints;

/// <summary>Chọn tuần mặc định cho API: tuần MỚI NHẤT đã có điểm (không phải "tuần hiện tại" có thể chưa chạy).</summary>
internal static class ApiWeek
{
    public static async Task<DateOnly?> ResolveAsync(TrendHubDbContext db, DateOnly? week, CancellationToken ct) =>
        week ?? await db.VideoScores.MaxAsync(s => (DateOnly?)s.Week, ct);

    public static async Task<DateOnly?> ResolveHotAsync(TrendHubDbContext db, DateOnly? week, CancellationToken ct) =>
        week ?? await db.WeeklyHotSounds.MaxAsync(s => (DateOnly?)s.Week, ct);
}
