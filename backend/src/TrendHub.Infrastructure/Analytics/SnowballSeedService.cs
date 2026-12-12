using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analytics;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure.Persistence;

// Đọc: analytics.video_score_weekly, core.video_hashtag, core.seed. Ghi: core.seed (nguồn Snowball).
// Gọi từ: SeedRefreshJob (sau ScoreJob), POST /api/analytics/recompute. Seed mới được VideoCollectPlanner dùng ở tuần sau.
namespace TrendHub.Infrastructure.Analytics;

public sealed record SnowballSummary(DateOnly Week, int TopVideos, int Added, int Updated, int Deactivated, string[] Tags);

/// <summary>
/// SeedRefresh "snowball": hashtag phổ biến trong top video ĐIỂM CAO của tuần → seed cho tuần sau.
/// Bổ sung cho Creative Center: Creative Center cho trend TOÀN US, snowball cho chủ đề đang chạy tốt
/// TRONG CHÍNH KHO của mình. Không tốn tiền (chỉ đọc DB).
/// </summary>
public sealed class SnowballSeedService(TrendHubDbContext db, IOptions<AnalyticsOptions> options, TimeProvider clock,
    ILogger<SnowballSeedService> log)
{
    private AnalyticsOptions O => options.Value;

    public async Task<SnowballSummary> RunAsync(DateOnly week, CancellationToken ct)
    {
        // ---- 1. Top X% video được xếp hạng của tuần (ít nhất SnowballMinTopVideos) ----
        var ranked = await db.VideoScores.CountAsync(s => s.Week == week && s.Rank != null, ct);
        var take = Math.Max(O.SnowballMinTopVideos, (int)Math.Ceiling(ranked * O.SnowballTopPercent / 100.0));
        var topIds = db.VideoScores.Where(s => s.Week == week && s.Rank != null && s.Rank <= take).Select(s => s.VideoId);

        // ---- 2. Đếm hashtag trên các video đó (mỗi video đếm 1 lần/hashtag) ----
        var counts = await db.VideoHashtags.Where(h => topIds.Contains(h.VideoId))
            .GroupBy(h => h.Tag).Select(g => new { Tag = g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Tag, x => x.N, ct);

        // ---- 3. Không lấy hashtag đã là seed của nguồn khác: đang bật (tránh trùng) hoặc seed TAY (kể cả đã tắt:
        //         người dùng tắt thì đừng tự bật lại) ----
        var hashtagSeeds = await db.Seeds.Where(s => s.Kind == SeedKind.Hashtag).ToListAsync(ct);
        var exclude = hashtagSeeds
            .Where(s => s.Source != SeedSource.Snowball && (s.IsActive || s.Source == SeedSource.Manual))
            .Select(s => s.Value).ToHashSet();
        var picked = Snowball.Select(counts, exclude, O.SnowballMaxSeeds, O.SnowballMinVideos);

        // ---- 4. Upsert seed Snowball; tắt seed Snowball tuần trước không còn được chọn ----
        var now = clock.GetUtcNow();
        var byValue = hashtagSeeds.ToDictionary(s => s.Value);
        int added = 0, updated = 0;
        foreach (var (tag, _, rank) in picked)
        {
            if (byValue.TryGetValue(tag, out var seed))
            {
                // Seed cũ đã tắt của Creative Center/khác → chuyển thành Snowball và bật lại
                seed.Source = SeedSource.Snowball;
                seed.Rank = rank;
                seed.IsActive = true;
                updated++;
            }
            else
            {
                db.Seeds.Add(new Seed { Kind = SeedKind.Hashtag, Value = tag, Source = SeedSource.Snowball,
                    Rank = rank, FirstSeen = now, IsActive = true });
                added++;
            }
        }
        var pickedTags = picked.Select(p => p.Tag).ToHashSet();
        var stale = hashtagSeeds.Where(s => s.Source == SeedSource.Snowball && s.IsActive && !pickedTags.Contains(s.Value)).ToList();
        foreach (var s in stale) s.IsActive = false;
        await db.SaveChangesAsync(ct);

        log.LogInformation("Snowball tuần {Week}: top {Top} video → {Tags} (+{Added}, cập nhật {Updated}, tắt {Off})",
            week, take, string.Join(", ", pickedTags), added, updated, stale.Count);
        return new SnowballSummary(week, Math.Min(take, ranked), added, updated, stale.Count, pickedTags.ToArray());
    }
}
