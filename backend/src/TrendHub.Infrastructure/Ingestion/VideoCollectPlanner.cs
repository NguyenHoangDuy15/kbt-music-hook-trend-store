using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure.Apify;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Infrastructure.Ingestion;

/// <summary>Kế hoạch 1 lần lấy video: input cho actor + bảng tra seed_id để ghi nguồn gốc video.</summary>
public sealed record VideoCollectPlan(VideoCollectQuery Query, IReadOnlyDictionary<string, long> SeedIds)
{
    /// <summary>Khóa tra seed: "Search:christmas outfit", "Sound:7211105586333632514".</summary>
    public static string Key(VideoChannel channel, string value) => $"{channel}:{value.Trim().ToLowerInvariant()}";
}

/// <summary>
/// Quyết định TUẦN NÀY tìm video theo những gì (chưa tiêu tiền, chỉ đọc/ghi DB):
///   1. Từ khóa: seed Keyword/Hashtag đang bật — seed nhập tay (Creative Center) ưu tiên, rồi theo hạng.
///      Hashtag cũng được TÌM NHƯ TỪ KHÓA vì feed hashtag của actor chỉ trả video cũ "top mọi thời đại".
///   2. Nhạc hot: top bài của lần lấy chart gần nhất (xen kẽ Viral 50 và Top 50) → ghi thành seed Sound.
///   3. Feed For You US: số lượng cố định.
/// </summary>
public sealed class VideoCollectPlanner(TrendHubDbContext db, IOptions<ApifyOptions> options, TimeProvider clock)
{
    private VideoActorOptions O => options.Value.VideoActor;

    public async Task<VideoCollectPlan> BuildWeeklyAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var seedIds = new Dictionary<string, long>();

        // ---- 1. Từ khóa ----
        var keywordSeeds = await db.Seeds
            .Where(s => s.IsActive && (s.Kind == SeedKind.Keyword || s.Kind == SeedKind.Hashtag))
            .OrderBy(s => s.Source == SeedSource.Manual ? 0 : 1)
            .ThenBy(s => s.Rank ?? int.MaxValue)
            .ThenBy(s => s.LastUsed)
            .Take(O.KeywordSeeds)
            .ToListAsync(ct);
        var searches = new List<string>();
        foreach (var s in keywordSeeds)
        {
            var text = s.Kind == SeedKind.Hashtag ? BrandedContent.NormalizeTag(s.Value) : s.Value.Trim();
            if (text.Length == 0 || searches.Contains(text, StringComparer.OrdinalIgnoreCase)) continue;
            searches.Add(text);
            seedIds[VideoCollectPlan.Key(VideoChannel.Search, text)] = s.Id;
            s.LastUsed = now;
        }

        // ---- 2. Nhạc hot ----
        var sounds = new List<string>();
        if (O.HotSounds > 0 && await db.SoundChartEntries.MaxAsync(e => (long?)e.RunId, ct) is { } lastRun)
        {
            var entries = await db.SoundChartEntries.Where(e => e.RunId == lastRun)
                .Select(e => new { e.MusicId, e.Chart, e.Rank }).ToListAsync(ct);
            // Xen kẽ Viral 1, Top 1, Viral 2, Top 2… → vừa bài sắp hot vừa bài đang hot
            var hot = entries.OrderBy(e => e.Rank).ThenBy(e => e.Chart == SoundChart.Viral50 ? 0 : 1)
                .Select(e => e.MusicId).Distinct().Take(O.HotSounds).ToList();

            var existing = await db.Seeds.Where(s => s.Kind == SeedKind.Sound && hot.Contains(s.Value))
                .ToDictionaryAsync(s => s.Value, ct);
            for (var i = 0; i < hot.Count; i++)
            {
                if (!existing.TryGetValue(hot[i], out var seed))
                {
                    seed = new Seed { Kind = SeedKind.Sound, Value = hot[i], Source = SeedSource.HotSound, FirstSeen = now };
                    db.Seeds.Add(seed);
                    existing[hot[i]] = seed;
                }
                seed.Rank = i + 1;
                seed.LastUsed = now;
                seed.IsActive = true;
                sounds.Add(hot[i]);
            }
        }
        await db.SaveChangesAsync(ct);   // để seed mới có Id
        foreach (var s in db.Seeds.Local.Where(s => s.Kind == SeedKind.Sound && sounds.Contains(s.Value)))
            seedIds[VideoCollectPlan.Key(VideoChannel.Sound, s.Value)] = s.Id;

        // ---- 3. Hashtag theo mùa (tùy chọn, không có seed) ----
        var hashtags = O.SeasonalHashtags.Select(BrandedContent.NormalizeTag).Where(t => t.Length > 0).Distinct().ToList();

        return new VideoCollectPlan(Query(searches, hashtags, sounds, O.FeedItems), seedIds);
    }

    /// <summary>Nút "Lấy thêm video" (Bước 5): 1 từ khóa / hashtag / sound, ~100 video.</summary>
    public async Task<VideoCollectPlan> BuildManualAsync(SeedKind kind, string value, CancellationToken ct)
    {
        var v = kind == SeedKind.Hashtag ? BrandedContent.NormalizeTag(value) : value.Trim();
        var seed = await db.Seeds.FirstOrDefaultAsync(s => s.Kind == kind && s.Value == v, ct);
        var channel = kind == SeedKind.Sound ? VideoChannel.Sound : VideoChannel.Search;
        var seedIds = new Dictionary<string, long>();
        if (seed is not null) seedIds[VideoCollectPlan.Key(channel, v)] = seed.Id;

        var q = kind == SeedKind.Sound
            ? Query([], [], [v], 0) with { ItemsPerSound = O.ManualItems, MaxItems = O.ManualItems + 1 }
            : Query([v], [], [], 0) with { ItemsPerSearch = O.ManualItems, MaxItems = O.ManualItems };
        return new VideoCollectPlan(q, seedIds);
    }

    /// <summary>
    /// Kế hoạch "chỉ để tra seed" khi NHẬP LẠI 1 run cũ: không cần biết tuần đó đã tìm gì,
    /// chỉ cần bảng khóa → seed_id của MỌI seed (kể cả đã tắt) để nối video_source về đúng seed.
    /// </summary>
    public async Task<VideoCollectPlan> BuildSeedLookupAsync(CancellationToken ct)
    {
        var seedIds = new Dictionary<string, long>();
        foreach (var s in await db.Seeds.ToListAsync(ct))
        {
            var key = s.Kind switch
            {
                SeedKind.Sound => VideoCollectPlan.Key(VideoChannel.Sound, s.Value),
                SeedKind.Hashtag => VideoCollectPlan.Key(VideoChannel.Search, BrandedContent.NormalizeTag(s.Value)),
                _ => VideoCollectPlan.Key(VideoChannel.Search, s.Value),
            };
            seedIds.TryAdd(key, s.Id);
        }
        return new VideoCollectPlan(Query([], [], [], 0), seedIds);
    }

    private VideoCollectQuery Query(List<string> searches, List<string> hashtags, List<string> sounds, int feed)
    {
        // +1 mỗi sound: actor trả thêm 1 dòng "sound" (thông tin bài) cho mỗi sound đầu vào
        var maxItems = (searches.Count + hashtags.Count) * O.ItemsPerSearch + sounds.Count * (O.ItemsPerSound + 1) + feed;
        return new VideoCollectQuery(searches, hashtags, sounds, feed, O.ItemsPerSearch, O.ItemsPerSound,
            O.PostedWithinDays, maxItems, MaxChargeUsd: 0m);   // trần tiền do service tính
    }
}
