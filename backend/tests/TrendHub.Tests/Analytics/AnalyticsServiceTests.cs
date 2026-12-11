using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Domain.Raw;
using TrendHub.Infrastructure.Analytics;
using TrendHub.Tests.Support;

namespace TrendHub.Tests.Analytics;

/// <summary>Điểm video, 150 nhạc hot, snowball — chạy SQL thật trên Postgres (Testcontainers).</summary>
[Collection("db")]
public sealed class AnalyticsServiceTests(PostgresFixture pg) : IAsyncLifetime
{
    public Task InitializeAsync() => pg.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    // Tuần 7/12/2026; "bây giờ" = thứ 6 11/12 12:00 UTC
    private static readonly DateOnly Week = new(2026, 12, 7);
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly IOptions<AnalyticsOptions> Opts = Options.Create(new AnalyticsOptions
        { SnowballMinTopVideos = 2, SnowballMinVideos = 2, SnowballMaxSeeds = 5 });

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Thêm 1 video + snapshot. ageHours = tuổi video lúc snapshot.</summary>
    private static void AddVideo(Persistence db, long runId, string id, long plays, long likes = 0, double ageHours = 10,
        bool ad = false, bool branded = false, string? music = null, string[]? tags = null, DateTimeOffset? at = null)
    {
        var observed = at ?? Now;
        db.Ctx.Videos.Add(new Video
        {
            VideoId = id, Url = $"https://www.tiktok.com/video/{id}", CreatedAtTiktok = observed.AddHours(-ageHours),
            IsAd = ad, IsBranded = branded, MusicId = music, FirstSeenAt = observed, LastSeenAt = observed,
        });
        db.Ctx.VideoSnapshots.Add(new VideoSnapshot { VideoId = id, ObservedAt = observed, Plays = plays, Likes = likes, RunId = runId });
        foreach (var t in tags ?? []) db.Ctx.VideoHashtags.Add(new VideoHashtag { VideoId = id, Tag = t });
    }

    private sealed record Persistence(TrendHub.Infrastructure.Persistence.TrendHubDbContext Ctx);

    private static async Task<long> AddRunAsync(TrendHub.Infrastructure.Persistence.TrendHubDbContext db,
        IngestTrigger trigger = IngestTrigger.Weekly)
    {
        var run = new IngestRun { Source = "apify", Actor = "test", Trigger = trigger, Status = IngestStatus.Succeeded, StartedAt = Now };
        db.IngestRuns.Add(run);
        await db.SaveChangesAsync();
        return run.Id;
    }

    [Fact]
    public async Task Scores_rank_clean_videos_and_rerun_is_idempotent()
    {
        await using (var db = pg.NewContext())
        {
            var run = await AddRunAsync(db);
            var p = new Persistence(db);
            AddVideo(p, run, "fast", plays: 100_000, likes: 10_000, ageHours: 10);    // 10k view/giờ, engagement cao
            AddVideo(p, run, "slow", plays: 1_000, likes: 10, ageHours: 100);         // 10 view/giờ
            AddVideo(p, run, "ad", plays: 500_000, likes: 50_000, ageHours: 10, ad: true);
            AddVideo(p, run, "zero", plays: 0);
            await db.SaveChangesAsync();
        }

        VideoScoreSummary first;
        await using (var db = pg.NewContext())
            first = await new VideoScoreService(db, NullLogger<VideoScoreService>.Instance).ComputeAsync(Week, default);
        await using (var db = pg.NewContext())
            await new VideoScoreService(db, NullLogger<VideoScoreService>.Instance).ComputeAsync(Week, default);   // chạy lại

        Assert.Equal(4, first.Videos);
        Assert.Equal(2, first.Ranked);                                     // ad + zero không có hạng
        await using var check = pg.NewContext();
        var s = await check.VideoScores.ToDictionaryAsync(x => x.VideoId);
        Assert.Equal(4, s.Count);                                          // chạy lại không nhân đôi
        Assert.Equal(1, s["fast"].Rank);
        Assert.Equal(2, s["slow"].Rank);
        Assert.Null(s["ad"].Rank);
        Assert.False(s["ad"].Eligible);
        Assert.Equal(10_000, s["fast"].Velocity, 3);
        Assert.False(s["fast"].VelocityFromDelta);
    }

    [Fact]
    public async Task Velocity_uses_delta_when_an_older_snapshot_exists()
    {
        await using (var db = pg.NewContext())
        {
            var run = await AddRunAsync(db);
            AddVideo(new Persistence(db), run, "v", plays: 50_000, ageHours: 100);
            // Snapshot cũ hơn 24h: 26,000 view → Δ = 24,000 / 24h = 1,000 view/giờ (plays/tuổi chỉ ra 500)
            db.VideoSnapshots.Add(new VideoSnapshot { VideoId = "v", ObservedAt = Now.AddHours(-24), Plays = 26_000, RunId = run });
            await db.SaveChangesAsync();
        }
        await using (var db = pg.NewContext())
            await new VideoScoreService(db, NullLogger<VideoScoreService>.Instance).ComputeAsync(Week, default);

        await using var check = pg.NewContext();
        var s = await check.VideoScores.SingleAsync();
        Assert.True(s.VelocityFromDelta);
        Assert.Equal(1_000, s.Velocity, 3);
    }

    [Fact]
    public async Task Hot_sounds_merge_chart_and_video_usage()
    {
        await using (var db = pg.NewContext())
        {
            var weekly = await AddRunAsync(db);
            var manual = await AddRunAsync(db, IngestTrigger.Manual);
            var p = new Persistence(db);
            AddVideo(p, weekly, "v1", plays: 1000, music: "m-video");
            AddVideo(p, weekly, "v2", plays: 2000, music: "m-video");
            AddVideo(p, weekly, "v3", plays: 3000, music: "m-chart");
            db.Sounds.AddRange(new Sound { MusicId = "m-chart", Title = "Chart song", IsCommerceMusic = true },
                               new Sound { MusicId = "m-manual" }, new Sound { MusicId = "m-old" });
            db.SoundChartEntries.AddRange(
                new SoundChartEntry { MusicId = "m-chart", Chart = SoundChart.Top50, Rank = 5, ObservedAt = Now, RunId = weekly },
                new SoundChartEntry { MusicId = "m-chart", Chart = SoundChart.Viral50, Rank = 2, ObservedAt = Now, RunId = weekly },
                new SoundChartEntry { MusicId = "m-manual", Chart = SoundChart.Viral50, Rank = 40, IsNew = true, ObservedAt = Now, RunId = manual },
                // Tuần TRƯỚC → không tính
                new SoundChartEntry { MusicId = "m-old", Chart = SoundChart.Top50, Rank = 1, ObservedAt = Now.AddDays(-10), RunId = weekly });
            await db.SaveChangesAsync();
        }
        await using (var db = pg.NewContext())
            await new VideoScoreService(db, NullLogger<VideoScoreService>.Instance).ComputeAsync(Week, default);
        HotSoundSummary sum;
        await using (var db = pg.NewContext())
            sum = await new HotSoundService(db, Opts, NullLogger<HotSoundService>.Instance).ComputeAsync(Week, default);
        await using (var db = pg.NewContext())   // chạy lại: thay danh sách, không nhân đôi
            await new HotSoundService(db, Opts, NullLogger<HotSoundService>.Instance).ComputeAsync(Week, default);

        Assert.Equal((3, 2, 1), (sum.Saved, sum.FromChart, sum.FromVideosOnly));
        await using var check = pg.NewContext();
        var hot = await check.WeeklyHotSounds.OrderBy(h => h.Rank).ToListAsync();
        Assert.Equal(["m-chart", "m-manual", "m-video"], hot.Select(h => h.MusicId));
        Assert.Equal(2, hot[0].BestChartRank);                              // hạng tốt nhất giữa 2 chart
        Assert.Equal(["top50", "viral50", "video_usage"], hot[0].Sources);   // chart (a→z) rồi đến video
        Assert.True(hot[0].IsCommerceMusic);
        Assert.Contains("manual_refresh", hot[1].Sources);
        Assert.True(hot[1].IsNew);
        Assert.Equal(2, hot[2].UsVideoCount);
        Assert.Equal(3000, hot[2].VideoPlays);
    }

    [Fact]
    public async Task Snowball_turns_top_video_hashtags_into_seeds_for_next_week()
    {
        await using (var db = pg.NewContext())
        {
            var run = await AddRunAsync(db);
            var p = new Persistence(db);
            AddVideo(p, run, "a", plays: 900_000, likes: 90_000, tags: ["winterarc", "fyp", "holidayhaul"]);
            AddVideo(p, run, "b", plays: 800_000, likes: 80_000, tags: ["winterarc", "fyp", "holidayhaul"]);
            AddVideo(p, run, "c", plays: 10, ageHours: 500, tags: ["notpopular"]);
            db.Seeds.AddRange(
                new Seed { Kind = SeedKind.Hashtag, Value = "holidayhaul", Source = SeedSource.CreativeCenter, IsActive = true },
                new Seed { Kind = SeedKind.Hashtag, Value = "lastweek", Source = SeedSource.Snowball, IsActive = true });
            await db.SaveChangesAsync();
        }
        await using (var db = pg.NewContext())
            await new VideoScoreService(db, NullLogger<VideoScoreService>.Instance).ComputeAsync(Week, default);
        SnowballSummary sum;
        await using (var db = pg.NewContext())
            sum = await new SnowballSeedService(db, Opts, new FixedClock(Now), NullLogger<SnowballSeedService>.Instance)
                .RunAsync(Week, default);

        Assert.Equal(["winterarc"], sum.Tags);          // fyp: chung chung; holidayhaul: đã là seed Creative Center
        Assert.Equal((1, 1), (sum.Added, sum.Deactivated));
        await using var check = pg.NewContext();
        var seeds = await check.Seeds.ToDictionaryAsync(s => s.Value);
        Assert.Equal(SeedSource.Snowball, seeds["winterarc"].Source);
        Assert.False(seeds["lastweek"].IsActive);
        Assert.Equal(SeedSource.CreativeCenter, seeds["holidayhaul"].Source);
    }
}
