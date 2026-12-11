using Microsoft.EntityFrameworkCore;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Worker;

/// <summary>
/// Chạy 1 lần lúc Worker khởi động: kiểm tra kết nối DB và schema đã migrate chưa.
/// Worker KHÔNG tự chạy migration (migration là bước deploy riêng bằng efbundle, user owner).
/// </summary>
public sealed class StartupCheck(IServiceScopeFactory scopes, ILogger<StartupCheck> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TrendHubDbContext>();

        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count > 0)
        {
            log.LogError("DB còn {Count} migration chưa áp dụng: {List}. Chạy efbundle trước.",
                pending.Count, string.Join(", ", pending));
            return;
        }
        var videos = await db.Videos.CountAsync(ct);
        var sounds = await db.Sounds.CountAsync(ct);
        log.LogInformation("Worker sẵn sàng. DB đã cập nhật schema. video={Videos}, sound={Sounds}", videos, sounds);
    }
}
