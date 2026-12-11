using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrendHub.Application.Budget;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Domain.Raw;
using TrendHub.Infrastructure.Apify;
using TrendHub.Infrastructure.Ingestion;
using TrendHub.Infrastructure.Persistence;
using TrendHub.Tests.Support;

namespace TrendHub.Tests.Ingestion;

/// <summary>Luật chọn hashtag (hàm thuần) — không cần DB.</summary>
public sealed class HashtagTrendSelectorTests
{
    private static HashtagTrendRow Row(string name, int rank, string? stage = null, bool? promoted = null) =>
        new(name, rank, stage, null, null, promoted, null);

    [Fact]
    public void Orders_rising_then_peaking_then_unknown_then_fading_and_reranks()
    {
        var picked = HashtagTrendSelector.Select(
        [
            Row("wrapped", 1, "fading"), Row("lunch", 2, "peaking"), Row("tie", 3, "rising"),
            Row("mystery", 4), Row("snow", 5, "rising"),
        ], max: 10);

        Assert.Equal(["tie", "snow", "lunch", "mystery", "wrapped"], picked.Select(p => p.Row.Name));
        Assert.Equal([1, 2, 3, 4, 5], picked.Select(p => p.SeedRank));
    }

    [Fact]
    public void Drops_promoted_branded_and_duplicates_then_takes_max()
    {
        var picked = HashtagTrendSelector.Select(
        [
            Row("sale", 1, "rising", promoted: true), Row("tiktokshop", 2, "rising"), Row("nikeambassador", 3),
            Row("cozy", 4), Row("cozy", 9), Row("a", 5), Row("b", 6),
        ], max: 2);

        Assert.Equal(["cozy", "a"], picked.Select(p => p.Row.Name));
    }
}

/// <summary>Luồng lấy hashtag với Postgres THẬT, nguồn + ngân sách GIẢ (không tốn tiền).</summary>
[Collection("db")]
public sealed class HashtagTrendIngestionTests(PostgresFixture pg) : IAsyncLifetime
{
    public Task InitializeAsync() => pg.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private const string ActorId = "fake~hashtags";

    private sealed class FakeSource(SourceRunResult<HashtagTrendRow> result) : ISeedSource
    {
        public int Calls { get; private set; }
        public string Name => "fake";
        public string Actor => ActorId;
        public decimal EstimateCostUsd(int maxHashtags) => maxHashtags * 0.002m;
        public Task<SourceRunResult<HashtagTrendRow>> FetchAsync(HashtagTrendQuery q, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    private sealed class AllowBudget : IBudgetGuard
    {
        public BudgetBucket? Bucket { get; private set; }
        public Task<BudgetDecision> CheckAsync(BudgetBucket b, string a, decimal e, CancellationToken ct)
        {
            Bucket = b;
            return Task.FromResult(BudgetDecision.Ok());
        }
    }

    private static SourceRunResult<HashtagTrendRow> Result(string status, params string[] names) =>
        new("RUN", "DS", status, 0.06m, names.Select(n => $"{{\"hashtag_name\":\"{n}\"}}").ToList(),
            names.Select((n, i) => new HashtagTrendRow(n, i + 1, "rising", 100, 1000, false, null)).ToList(), 0);

    private static HashtagTrendIngestionService Service(TrendHubDbContext db, ISeedSource src, IBudgetGuard budget) =>
        new(db, src, budget, Options.Create(new ApifyOptions()), TimeProvider.System,
            NullLogger<HashtagTrendIngestionService>.Instance);

    [Fact]
    public async Task Upserts_seeds_keeps_manual_and_deactivates_last_weeks_trends()
    {
        await using (var db = pg.NewContext())
        {
            db.Seeds.AddRange(
                new Seed { Kind = SeedKind.Hashtag, Value = "oldtrend", Source = SeedSource.CreativeCenter, Rank = 1 },
                new Seed { Kind = SeedKind.Hashtag, Value = "cozy", Source = SeedSource.Manual, Rank = 7 },
                new Seed { Kind = SeedKind.Hashtag, Value = "mine", Source = SeedSource.Manual });
            await db.SaveChangesAsync();
        }

        var budget = new AllowBudget();
        HashtagTrendSummary sum;
        await using (var db = pg.NewContext())
            sum = await Service(db, new FakeSource(Result("SUCCEEDED", "newtrend", "cozy")), budget)
                .RunAsync(IngestTrigger.Weekly, "test", CancellationToken.None);

        Assert.Equal(IngestStatus.Succeeded, sum.Status);
        Assert.Equal((1, 1, 1), (sum.Added, sum.Updated, sum.Deactivated));
        Assert.Equal(BudgetBucket.WeeklySeeds, budget.Bucket);

        await using var check = pg.NewContext();
        var seeds = await check.Seeds.ToDictionaryAsync(s => s.Value);
        Assert.Equal(SeedSource.CreativeCenter, seeds["newtrend"].Source);
        Assert.Equal(1, seeds["newtrend"].Rank);
        Assert.Equal(SeedSource.Manual, seeds["cozy"].Source);   // seed tay giữ nguồn + hạng
        Assert.Equal(7, seeds["cozy"].Rank);
        Assert.False(seeds["oldtrend"].IsActive);                // trend tuần trước → tắt
        Assert.True(seeds["mine"].IsActive);                     // seed tay không bao giờ bị tắt
        Assert.Equal(2, await check.VendorPayloads.CountAsync());
    }

    [Fact]
    public async Task Second_run_within_refresh_window_is_free_skip()
    {
        var src = new FakeSource(Result("SUCCEEDED", "a"));
        await using (var db = pg.NewContext())
            await Service(db, src, new AllowBudget()).RunAsync(IngestTrigger.Weekly, "t", CancellationToken.None);
        HashtagTrendSummary second;
        await using (var db = pg.NewContext())
            second = await Service(db, src, new AllowBudget()).RunAsync(IngestTrigger.Weekly, "t", CancellationToken.None);

        Assert.Equal(IngestStatus.Skipped, second.Status);
        Assert.Null(second.IngestRunId);                          // không ghi ingest_run
        Assert.Equal(1, src.Calls);                               // không gọi Apify lần 2
    }

    [Fact]
    public async Task Failed_run_keeps_existing_seeds()
    {
        await using (var db = pg.NewContext())
        {
            db.Seeds.Add(new Seed { Kind = SeedKind.Hashtag, Value = "oldtrend", Source = SeedSource.CreativeCenter });
            await db.SaveChangesAsync();
        }
        HashtagTrendSummary sum;
        await using (var db = pg.NewContext())
            sum = await Service(db, new FakeSource(Result("FAILED")), new AllowBudget())
                .RunAsync(IngestTrigger.Weekly, "t", CancellationToken.None);

        Assert.Equal(IngestStatus.Failed, sum.Status);
        await using var check = pg.NewContext();
        Assert.True((await check.Seeds.SingleAsync()).IsActive);
        Assert.Equal(IngestStatus.Failed, (await check.IngestRuns.SingleAsync()).Status);
    }
}
