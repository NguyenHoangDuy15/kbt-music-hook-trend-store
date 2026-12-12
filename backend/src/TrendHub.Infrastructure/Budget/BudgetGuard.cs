using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Budget;
using TrendHub.Domain;
using TrendHub.Infrastructure.Apify;
using TrendHub.Infrastructure.Persistence;

// Cài IBudgetGuard. Đọc: raw.ingest_run + Apify GET /v2/users/me/limits. Không ghi gì.
// Gọi bởi: 3 service ingestion TRƯỚC khi gọi Apify, và các endpoint kiểm tra nút (GET /api/collect/check, /api/sounds/refresh).
namespace TrendHub.Infrastructure.Budget;

/// <summary>
/// Gom số liệu chi tiêu rồi hỏi BudgetPolicy (luật thuần) xem có được chạy không.
/// Chi tiêu tháng = MAX(tổng cost_usd trong DB, số Apify báo) → tính cả các run bạn bấm tay trên Apify Console.
/// </summary>
public sealed class BudgetGuard(
    TrendHubDbContext db, ApifyClient apify, IOptions<ApifyBudgetOptions> options,
    TimeProvider clock, ILogger<BudgetGuard> log) : IBudgetGuard
{
    public async Task<BudgetDecision> CheckAsync(BudgetBucket bucket, string actor, decimal estimateUsd, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);

        // 1) Số Apify báo (nguồn sự thật về tiền). Lỗi mạng → chỉ dùng số trong DB.
        decimal apifyReported = 0;
        try
        {
            var usage = await apify.GetMonthlyUsageAsync(ct);
            apifyReported = usage.MonthlyUsageUsd;
            if (usage.CycleStart is { } cs) monthStart = cs;   // chu kỳ tính tiền Apify có thể không trùng ngày 1
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("Không đọc được usage từ Apify ({Msg}) → dùng số liệu trong DB", ex.Message);
        }

        // 2) Số trong DB: mọi run Apify từ đầu chu kỳ (run Skipped không tốn tiền → bỏ)
        var runs = db.IngestRuns.AsNoTracking()
            .Where(r => r.Source == "apify" && r.StartedAt >= monthStart && r.Status != IngestStatus.Skipped);

        var localMonth = await runs.SumAsync(r => (decimal?)r.CostUsd, ct) ?? 0m;

        // 3) Riêng loại nút này (vd nút nhạc): đã tiêu bao nhiêu, lần cuối bấm lúc nào (để tính thời gian chờ)
        var trigger = TriggerOf(bucket);
        var bucketRuns = runs.Where(r => r.Actor == actor && r.Trigger == trigger);
        var bucketSpent = await bucketRuns.SumAsync(r => (decimal?)r.CostUsd, ct) ?? 0m;
        var lastRun = await bucketRuns.MaxAsync(r => (DateTimeOffset?)r.StartedAt, ct);

        // Lấy số LỚN HƠN: an toàn khi 1 trong 2 nguồn thiếu (run bấm tay trên Apify Console, hoặc Apify chưa cập nhật)
        var spend = new SpendSnapshot(Math.Max(localMonth, apifyReported), bucketSpent, lastRun);
        var decision = BudgetPolicy.Decide(bucket, estimateUsd, spend, options.Value, now);
        log.LogInformation("Budget {Bucket}: tháng ${Month:0.000} (DB ${Local:0.000}, Apify ${Apify:0.000}), ước tính ${Est:0.000} → {Result}",
            bucket, spend.MonthSpentUsd, localMonth, apifyReported, estimateUsd, decision.Allowed ? "OK" : decision.Reason);
        return decision;
    }

    private static IngestTrigger TriggerOf(BudgetBucket b) => b switch
    {
        BudgetBucket.ManualSounds or BudgetBucket.ManualVideos => IngestTrigger.Manual,
        BudgetBucket.Pilot => IngestTrigger.Pilot,
        _ => IngestTrigger.Weekly,
    };
}
