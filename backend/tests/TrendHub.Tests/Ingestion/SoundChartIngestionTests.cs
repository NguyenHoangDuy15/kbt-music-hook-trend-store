using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TrendHub.Application.Budget;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Infrastructure.Ingestion;
using TrendHub.Infrastructure.Persistence;
using TrendHub.Tests.Support;

namespace TrendHub.Tests.Ingestion;

/// <summary>
/// Test luồng nạp nhạc với Postgres THẬT (Testcontainers) nhưng nguồn + BudgetGuard GIẢ
/// → kiểm tra logic upsert/ghi sổ/ngân sách mà không tốn 1 cent Apify.
/// </summary>
[Collection("db")]
public sealed class SoundChartIngestionTests(PostgresFixture pg) : IAsyncLifetime
{
    public Task InitializeAsync() => pg.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class FakeSource(Func<SourceRunResult<SoundChartRow>> result) : ISoundChartSource
    {
        public int Calls { get; private set; }
        public string Name => "fake";
        public string Actor => "fake~actor";
        public decimal EstimateCostUsd(bool onlyNew) => 0.31m;
        public Task<SourceRunResult<SoundChartRow>> FetchAsync(SoundChartQuery q, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(result());
        }
    }

    private sealed class FakeBudget(BudgetDecision decision) : IBudgetGuard
    {
        public Task<BudgetDecision> CheckAsync(BudgetBucket b, string a, decimal e, CancellationToken ct) => Task.FromResult(decision);
    }

    private static SoundChartRow Row(string id, SoundChart chart, int rank, string? title) =>
        new(id, chart, rank, null, null, false, 100, null, title, "artist", false, true, true, 30, null, null, null);

    private static SourceRunResult<SoundChartRow> Result(params SoundChartRow[] rows) =>
        new("RUN", "DS", "SUCCEEDED", 0.30m, rows.Select(r => $"{{\"clipId\":\"{r.MusicId}\"}}").ToList(), rows, 0);

    private SoundChartIngestionService Service(TrendHubDbContext db, ISoundChartSource src, IBudgetGuard budget) =>
        new(db, src, budget, TimeProvider.System, NullLogger<SoundChartIngestionService>.Instance);

    [Fact]
    public async Task First_run_creates_sounds_chart_rows_raw_and_ledger()
    {
        await using var db = pg.NewContext();
        var src = new FakeSource(() => Result(Row("m1", SoundChart.Top50, 1, "Song 1"), Row("m2", SoundChart.Viral50, 1, "Song 2")));

        var s = await Service(db, src, new FakeBudget(BudgetDecision.Ok())).RunAsync(IngestTrigger.Weekly, false, "test", default);

        Assert.Equal(IngestStatus.Succeeded, s.Status);
        Assert.Equal(2, s.NewSounds);
        await using var check = pg.NewContext();
        Assert.Equal(2, await check.Sounds.CountAsync());
        Assert.Equal(2, await check.SoundChartEntries.CountAsync());
        Assert.Equal(2, await check.VendorPayloads.CountAsync());
        var run = await check.IngestRuns.SingleAsync();
        Assert.Equal(0.30m, run.CostUsd);
        Assert.Equal("RUN", run.ApifyRunId);
        Assert.Equal(2, run.ItemCount);
    }

    [Fact]
    public async Task Second_run_does_not_duplicate_sounds_and_keeps_known_fields()
    {
        await using (var db = pg.NewContext())
            await Service(db, new FakeSource(() => Result(Row("m1", SoundChart.Top50, 2, "Song 1"))), new FakeBudget(BudgetDecision.Ok()))
                .RunAsync(IngestTrigger.Weekly, false, "test", default);

        SoundIngestSummary second;
        await using (var db = pg.NewContext())   // lần 2: nguồn thiếu title (null) + hạng mới
            second = await Service(db, new FakeSource(() => Result(Row("m1", SoundChart.Top50, 1, null))), new FakeBudget(BudgetDecision.Ok()))
                .RunAsync(IngestTrigger.Manual, true, "test", default);

        Assert.Equal(0, second.NewSounds);
        await using var check = pg.NewContext();
        var sound = await check.Sounds.SingleAsync();
        Assert.Equal("Song 1", sound.Title);                               // không bị ghi đè bằng null
        Assert.Equal([2, 1], await check.SoundChartEntries.OrderBy(e => e.Id).Select(e => e.Rank).ToListAsync());  // giữ lịch sử hạng
    }

    [Fact]
    public async Task Denied_budget_records_skipped_run_and_never_calls_source()
    {
        await using var db = pg.NewContext();
        var src = new FakeSource(() => throw new InvalidOperationException("không được gọi"));

        var s = await Service(db, src, new FakeBudget(BudgetDecision.Deny("Vượt trần tháng")))
            .RunAsync(IngestTrigger.Manual, true, "test", default);

        Assert.Equal(IngestStatus.Skipped, s.Status);
        Assert.Equal(0, src.Calls);
        await using var check = pg.NewContext();
        var run = await check.IngestRuns.SingleAsync();
        Assert.Equal(IngestStatus.Skipped, run.Status);
        Assert.Equal("Vượt trần tháng", run.Error);
    }

    [Fact]
    public async Task Source_failure_marks_run_failed_and_rethrows()
    {
        await using var db = pg.NewContext();
        var src = new FakeSource(() => throw new HttpRequestException("mạng lỗi"));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            Service(db, src, new FakeBudget(BudgetDecision.Ok())).RunAsync(IngestTrigger.Weekly, false, "test", default));

        await using var check = pg.NewContext();
        var run = await check.IngestRuns.SingleAsync();
        Assert.Equal(IngestStatus.Failed, run.Status);
        Assert.Contains("mạng lỗi", run.Error);
    }
}
