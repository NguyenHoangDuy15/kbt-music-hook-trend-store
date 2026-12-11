using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrendHub.Application.Budget;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure.Apify;
using TrendHub.Infrastructure.Ingestion;
using TrendHub.Infrastructure.Persistence;
using TrendHub.Tests.Support;

namespace TrendHub.Tests.Ingestion;

/// <summary>
/// Nạp video với Postgres THẬT nhưng nguồn + BudgetGuard GIẢ: kiểm tra chống trùng, lọc video cũ,
/// nối seed, lập kế hoạch từ seed + nhạc hot — không tốn 1 cent Apify.
/// </summary>
[Collection("db")]
public sealed class VideoIngestionTests(PostgresFixture pg) : IAsyncLifetime
{
    public Task InitializeAsync() => pg.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly IOptions<ApifyOptions> Opts = Options.Create(new ApifyOptions());

    private sealed class FakeSource(Func<VideoCollectQuery, SourceRunResult<VideoRow>> result) : IVideoSource
    {
        public List<VideoCollectQuery> Queries { get; } = [];
        public string Name => "fake";
        public string Actor => "fake~video";
        public decimal EstimateCostUsd(int maxItems) => maxItems * 0.00018m;
        public decimal ChargeCapUsd(decimal estimateUsd) => Math.Max(0.5m, estimateUsd);
        public Task<string> StartAsync(VideoCollectQuery q, CancellationToken ct)
        {
            Queries.Add(q);
            return Task.FromResult("RUN");
        }
        // Run "đã xong" của fake = kết quả dựng từ query gần nhất
        public Task<SourceRunResult<VideoRow>> CollectAsync(string runId, CancellationToken ct) =>
            Task.FromResult(result(Queries.Count > 0 ? Queries[^1] : EmptyQuery));
        private static readonly VideoCollectQuery EmptyQuery = new([], [], [], 0, 80, 90, 7, 0, 0m);
    }

    private sealed class FakeBudget(BudgetDecision d) : IBudgetGuard
    {
        public BudgetBucket? Bucket { get; private set; }
        public Task<BudgetDecision> CheckAsync(BudgetBucket b, string a, decimal e, CancellationToken ct)
        {
            Bucket = b;
            return Task.FromResult(d);
        }
    }

    private static VideoRow Video(string id, long plays, int ageDays = 1, VideoChannel channel = VideoChannel.Search,
        string? seed = "christmas outfit", string[]? tags = null, bool branded = false) =>
        new(id, $"https://www.tiktok.com/video/{id}", "caption", DateTimeOffset.UtcNow.AddDays(-ageDays), 15,
            "a1", "handle", "Nick", false, "m1", "Song", plays, 10, 1, 1, 1,
            tags ?? ["christmas"], false, false, branded, null, channel, seed);

    private static SourceRunResult<VideoRow> Result(params VideoRow[] rows) =>
        new("RUN", "DS", "SUCCEEDED", 0.05m, rows.Select(r => $"{{\"id\":\"{r.VideoId}\"}}").ToList(), rows, 0);

    private static VideoCollectPlan Plan(Dictionary<string, long>? seeds = null) =>
        new(new VideoCollectQuery(["christmas outfit"], [], [], 0, 80, 90, 7, 80, 0m), seeds ?? []);

    private static VideoIngestionService Service(TrendHubDbContext db, IVideoSource src, IBudgetGuard budget) =>
        new(db, src, budget, Opts, TimeProvider.System, NullLogger<VideoIngestionService>.Instance);

    [Fact]
    public async Task Running_twice_does_not_duplicate_videos_but_adds_snapshots()
    {
        await using (var db = pg.NewContext())
        {
            db.Seeds.Add(new Seed { Kind = SeedKind.Keyword, Value = "christmas outfit", Source = SeedSource.Manual });
            await db.SaveChangesAsync();
        }
        long seedId;
        await using (var db = pg.NewContext()) seedId = (await db.Seeds.SingleAsync()).Id;
        var plan = Plan(new() { [VideoCollectPlan.Key(VideoChannel.Search, "christmas outfit")] = seedId });

        VideoIngestSummary first, second;
        await using (var db = pg.NewContext())
            first = await Service(db, new FakeSource(_ => Result(Video("v1", 100), Video("v2", 50, tags: ["ad"], branded: true))),
                new FakeBudget(BudgetDecision.Ok())).RunAsync(IngestTrigger.Weekly, plan, "test", default);
        await using (var db = pg.NewContext())   // lần 2: v1 thấy lại với view mới, thêm v3
            second = await Service(db, new FakeSource(_ => Result(Video("v1", 900), Video("v3", 10))),
                new FakeBudget(BudgetDecision.Ok())).RunAsync(IngestTrigger.Weekly, plan, "test", default);

        Assert.Equal(2, first.NewVideos);
        Assert.Equal(1, second.NewVideos);
        await using var check = pg.NewContext();
        Assert.Equal(3, await check.Videos.CountAsync());                                    // không nhân đôi v1
        Assert.Equal([100L, 900L], await check.VideoSnapshots.Where(s => s.VideoId == "v1")
            .OrderBy(s => s.Id).Select(s => s.Plays!.Value).ToListAsync());                   // giữ lịch sử view
        Assert.Equal(4, await check.VideoSources.CountAsync(s => s.SeedId == seedId && s.Channel == VideoChannel.Search));
        Assert.True((await check.Videos.SingleAsync(v => v.VideoId == "v2")).IsBranded);
        Assert.Equal(1, await check.Authors.CountAsync());
        Assert.Equal(3, await check.VideoHashtags.CountAsync());                             // v1 christmas, v2 ad, v3 christmas
    }

    [Fact]
    public async Task Old_videos_stay_in_raw_but_not_in_core_and_duplicates_in_one_run_are_merged()
    {
        await using var db = pg.NewContext();
        var s = await Service(db,
            new FakeSource(_ => Result(Video("new", 1), Video("old", 1, ageDays: 400, channel: VideoChannel.Sound, seed: "m1"),
                Video("new", 1, channel: VideoChannel.Feed, seed: null))),
            new FakeBudget(BudgetDecision.Ok())).RunAsync(IngestTrigger.Weekly, Plan(), "test", default);

        Assert.Equal(1, s.TooOld);
        Assert.Equal(1, s.Kept);
        await using var check = pg.NewContext();
        Assert.Equal(["new"], await check.Videos.Select(v => v.VideoId).ToListAsync());
        Assert.Equal(3, await check.VendorPayloads.CountAsync());                             // raw giữ đủ
        Assert.Equal(1, await check.VideoSources.CountAsync());
    }

    [Fact]
    public async Task Empty_plan_is_skipped_without_calling_budget_or_source()
    {
        await using var db = pg.NewContext();
        var src = new FakeSource(_ => throw new InvalidOperationException("không được gọi"));
        var budget = new FakeBudget(BudgetDecision.Ok());
        var empty = new VideoCollectPlan(new VideoCollectQuery([], [], [], 0, 80, 90, 7, 0, 0m), new Dictionary<string, long>());

        var s = await Service(db, src, budget).RunAsync(IngestTrigger.Weekly, empty, "test", default);

        Assert.Equal(IngestStatus.Skipped, s.Status);
        Assert.Empty(src.Queries);
        Assert.Null(budget.Bucket);
    }

    [Fact]
    public async Task Video_budget_bucket_and_charge_cap_are_applied()
    {
        await using var db = pg.NewContext();
        var src = new FakeSource(_ => Result());
        var budget = new FakeBudget(BudgetDecision.Ok());

        await Service(db, src, budget).RunAsync(IngestTrigger.Manual, Plan(), "test", default);

        Assert.Equal(BudgetBucket.ManualVideos, budget.Bucket);
        Assert.Equal(0.5m, src.Queries.Single().MaxChargeUsd);                               // mức tối thiểu của actor
    }

    [Fact]
    public async Task Planner_uses_manual_seeds_first_and_hot_sounds_from_latest_chart()
    {
        await using (var db = pg.NewContext())
        {
            var now = DateTimeOffset.UtcNow;
            db.Seeds.AddRange(
                new Seed { Kind = SeedKind.Keyword, Value = "auto kw", Source = SeedSource.Snowball, Rank = 1, FirstSeen = now },
                new Seed { Kind = SeedKind.Hashtag, Value = "christmas", Source = SeedSource.Manual, Rank = 5, FirstSeen = now },
                new Seed { Kind = SeedKind.Keyword, Value = "off", Source = SeedSource.Manual, IsActive = false, FirstSeen = now });
            var run1 = new Domain.Raw.IngestRun { Source = "apify", StartedAt = now };
            var run2 = new Domain.Raw.IngestRun { Source = "apify", StartedAt = now };
            db.IngestRuns.AddRange(run1, run2);
            db.Sounds.AddRange(new Sound { MusicId = "old" }, new Sound { MusicId = "t1" }, new Sound { MusicId = "v1" }, new Sound { MusicId = "t2" });
            await db.SaveChangesAsync();
            db.SoundChartEntries.AddRange(
                new SoundChartEntry { MusicId = "old", Chart = SoundChart.Top50, Rank = 1, RunId = run1.Id, ObservedAt = now },
                new SoundChartEntry { MusicId = "t1", Chart = SoundChart.Top50, Rank = 1, RunId = run2.Id, ObservedAt = now },
                new SoundChartEntry { MusicId = "v1", Chart = SoundChart.Viral50, Rank = 1, RunId = run2.Id, ObservedAt = now },
                new SoundChartEntry { MusicId = "t2", Chart = SoundChart.Top50, Rank = 2, RunId = run2.Id, ObservedAt = now });
            await db.SaveChangesAsync();
        }

        var opts = Options.Create(new ApifyOptions { VideoActor = new() { HotSounds = 2, FeedItems = 600 } });
        VideoCollectPlan plan;
        await using (var db = pg.NewContext())
            plan = await new VideoCollectPlanner(db, opts, TimeProvider.System).BuildWeeklyAsync(default);

        Assert.Equal(["christmas", "auto kw"], plan.Query.Searches);        // nhập tay trước, seed tắt bị bỏ
        Assert.Equal(["v1", "t1"], plan.Query.Sounds);                       // lần chart MỚI NHẤT, Viral trước
        Assert.Equal(2 * 80 + 2 * 91 + 600, plan.Query.MaxItems);
        Assert.Equal(4, plan.SeedIds.Count);
        await using var check = pg.NewContext();
        Assert.Equal(2, await check.Seeds.CountAsync(s => s.Kind == SeedKind.Sound && s.Source == SeedSource.HotSound));
    }

    /// <summary>Nguồn giả: bắt đầu được nhưng CHỜ thì lỗi lần đầu (giống hết giờ chờ), lần sau trả kết quả.</summary>
    private sealed class TimeoutOnceSource(SourceRunResult<VideoRow> result) : IVideoSource
    {
        public int Starts { get; private set; }
        private int _collects;
        public string Name => "fake";
        public string Actor => "fake~video";
        public decimal EstimateCostUsd(int maxItems) => 0.1m;
        public decimal ChargeCapUsd(decimal estimateUsd) => 0.5m;
        public Task<string> StartAsync(VideoCollectQuery q, CancellationToken ct) { Starts++; return Task.FromResult("APIFY-123"); }
        public Task<SourceRunResult<VideoRow>> CollectAsync(string runId, CancellationToken ct) =>
            _collects++ == 0 ? throw new InvalidOperationException("Run APIFY-123 chưa xong sau 90 phút")
                             : Task.FromResult(result);
    }

    [Fact]
    public async Task Timeout_keeps_apify_run_id_and_import_recovers_without_new_run()
    {
        var src = new TimeoutOnceSource(Result(Video("v1", 100), Video("v2", 50)));
        long runId;
        await using (var db = pg.NewContext())
        {
            var svc = Service(db, src, new FakeBudget(BudgetDecision.Ok()));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.RunAsync(IngestTrigger.Weekly, Plan(), "test", CancellationToken.None));
        }
        await using (var db = pg.NewContext())
        {
            var failed = await db.IngestRuns.SingleAsync();
            Assert.Equal(IngestStatus.Failed, failed.Status);
            Assert.Equal("APIFY-123", failed.ApifyRunId);       // id run đã trả tiền KHÔNG bị mất
            runId = failed.Id;
        }

        VideoIngestSummary imported;
        await using (var db = pg.NewContext())
            imported = await Service(db, src, new FakeBudget(BudgetDecision.Deny("không được gọi")))
                .ImportAsync("APIFY-123", runId, Plan(), "test", CancellationToken.None);

        Assert.Equal(IngestStatus.Succeeded, imported.Status);
        Assert.Equal(runId, imported.IngestRunId);               // ghi vào đúng ingest_run cũ
        Assert.Equal(1, src.Starts);                             // không bắt đầu run Apify mới
        await using var check = pg.NewContext();
        Assert.Equal(2, await check.Videos.CountAsync());
        Assert.Equal(1, await check.IngestRuns.CountAsync());
        Assert.Equal(0.05m, (await check.IngestRuns.SingleAsync()).CostUsd);
    }

    [Fact]
    public async Task Import_refuses_a_run_that_already_succeeded()
    {
        long runId;
        await using (var db = pg.NewContext())
            runId = (await Service(db, new FakeSource(_ => Result(Video("v1", 1))), new FakeBudget(BudgetDecision.Ok()))
                .RunAsync(IngestTrigger.Weekly, Plan(), "t", CancellationToken.None)).IngestRunId;
        await using (var db = pg.NewContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Service(db, new FakeSource(_ => Result(Video("v1", 1))), new FakeBudget(BudgetDecision.Ok()))
                    .ImportAsync("RUN", runId, Plan(), "t", CancellationToken.None));
    }

    [Fact]
    public async Task Restart_after_crash_resumes_orphaned_run_instead_of_paying_again()
    {
        // Giả lập: Worker chết khi run đang chạy → dòng ingest_run kẹt "Running" nhưng đã có apify_run_id
        await using (var db = pg.NewContext())
        {
            db.IngestRuns.Add(new TrendHub.Domain.Raw.IngestRun
            {
                Source = "apify", Actor = "fake~video", Trigger = IngestTrigger.Weekly, Status = IngestStatus.Running,
                ApifyRunId = "OLD-RUN", StartedAt = DateTimeOffset.UtcNow.AddMinutes(-30),
            });
            await db.SaveChangesAsync();
        }

        var src = new FakeSource(_ => Result(Video("v1", 100)));
        VideoIngestSummary sum;
        await using (var db = pg.NewContext())
            sum = await Service(db, src, new FakeBudget(BudgetDecision.Ok()))
                .RunAsync(IngestTrigger.Weekly, Plan(), "schedule", CancellationToken.None);

        Assert.Equal(IngestStatus.Succeeded, sum.Status);
        Assert.Empty(src.Queries);                                // KHÔNG bắt đầu run Apify mới
        await using var check = pg.NewContext();
        var run = await check.IngestRuns.SingleAsync();           // không tạo ingest_run mới
        Assert.Equal("OLD-RUN", run.ApifyRunId);
        Assert.Equal(1, await check.Videos.CountAsync());
    }

    [Fact]
    public async Task Video_music_is_saved_to_sound_without_overwriting_chart_data()
    {
        await using (var db = pg.NewContext())
        {
            // Bài đã có từ chart (dữ liệu tốt hơn) → giữ tên; bài mới chỉ có trong video → tạo mới
            db.Sounds.Add(new Sound { MusicId = "m-chart", Title = "Official Title", IsCommerceMusic = true });
            await db.SaveChangesAsync();
        }
        var rows = new[]
        {
            Video("v1", 100) with { MusicId = "m-chart", MusicTitle = "original sound - x" },
            Video("v2", 100) with { MusicId = "m-new", MusicTitle = "New Song", MusicAuthor = "Artist", MusicDurationS = 30, MusicOriginal = false },
        };
        await using (var db = pg.NewContext())
            await Service(db, new FakeSource(_ => Result(rows)), new FakeBudget(BudgetDecision.Ok()))
                .RunAsync(IngestTrigger.Weekly, Plan(), "t", CancellationToken.None);

        await using var check = pg.NewContext();
        var sounds = await check.Sounds.ToDictionaryAsync(s => s.MusicId);
        Assert.Equal("Official Title", sounds["m-chart"].Title);
        Assert.True(sounds["m-chart"].IsCommerceMusic);
        Assert.Equal(("New Song", "Artist", 30, false),
            (sounds["m-new"].Title, sounds["m-new"].AuthorName, sounds["m-new"].DurationS, sounds["m-new"].IsOriginal));
    }
}
