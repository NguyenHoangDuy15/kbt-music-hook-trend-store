using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Budget;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Domain.Raw;
using TrendHub.Infrastructure.Apify;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Infrastructure.Ingestion;

/// <summary>Tóm tắt 1 lần lấy hashtag trend (Hangfire hiển thị trên dashboard).</summary>
/// <param name="Added">Seed mới tạo.</param>
/// <param name="Updated">Seed đã có, được bật lại / cập nhật hạng.</param>
/// <param name="Deactivated">Seed Creative Center tuần trước không còn trong bảng → tắt.</param>
public sealed record HashtagTrendSummary(
    long? IngestRunId, IngestStatus Status, int Rows, int Added, int Updated, int Deactivated,
    decimal CostUsd, string? Message);

/// <summary>
/// Luồng lấy hashtag trend Creative Center → bảng core.seed (thay cho việc chép tay mỗi tuần):
///   0. Đã lấy thành công trong RefreshMinHours (6 ngày)? → bỏ qua, KHÔNG ghi ingest_run, không tốn tiền
///   1. Ước tính chi phí → BudgetGuard (thiếu tiền → ghi run "Skipped", dừng)
///   2. Ghi ingest_run (Running) TRƯỚC khi tiêu tiền
///   3. Gọi actor → 4. lưu JSON gốc vào raw.vendor_payload
///   5. Lọc + xếp hạng (HashtagTrendSelector) → upsert core.seed (Kind=Hashtag, Source=CreativeCenter)
///   6. Tắt seed CreativeCenter cũ không còn trong bảng tuần này (trend đã qua)
///   7. Cập nhật ingest_run: trạng thái, số dòng, chi phí thật
///
/// Seed nhập tay (Source=Manual) KHÔNG bao giờ bị đổi nguồn hay bị tắt ở đây: người dùng chọn thì giữ.
/// </summary>
public sealed class HashtagTrendIngestionService(
    TrendHubDbContext db, ISeedSource source, IBudgetGuard budget, IOptions<ApifyOptions> options,
    TimeProvider clock, ILogger<HashtagTrendIngestionService> log)
{
    private HashtagActorOptions O => options.Value.HashtagActor;

    public async Task<HashtagTrendSummary> RunAsync(IngestTrigger trigger, string requestedBy, CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        // ---- 0. Còn "tươi" thì không lấy lại ----
        var freshSince = now.AddHours(-O.RefreshMinHours);
        var lastOk = await db.IngestRuns
            .Where(r => r.Actor == source.Actor && r.Status == IngestStatus.Succeeded && r.StartedAt >= freshSince)
            .MaxAsync(r => (DateTimeOffset?)r.StartedAt, ct);
        if (lastOk is { } last)
        {
            var msg = $"Hashtag trend đã lấy lúc {last:yyyy-MM-dd HH:mm} UTC (< {O.RefreshMinHours:0}h) → dùng lại seed hiện có";
            log.LogInformation("{Message}", msg);
            return new HashtagTrendSummary(null, IngestStatus.Skipped, 0, 0, 0, 0, 0, msg);
        }

        var estimate = source.EstimateCostUsd(O.MaxHashtags);
        var run = new IngestRun
        {
            Source = "apify", Actor = source.Actor, Trigger = trigger, RequestedBy = requestedBy,
            ParamsJson = JsonSerializer.Serialize(new
            {
                source = source.Name, country = O.Country, periodDays = O.PeriodDays,
                maxHashtags = O.MaxHashtags, estimateUsd = estimate,
            }),
            StartedAt = now, Status = IngestStatus.Running,
        };

        // ---- 1. Ngân sách ----
        var decision = await budget.CheckAsync(BudgetBucket.WeeklySeeds, source.Actor, estimate, ct);
        if (!decision.Allowed)
        {
            run.Status = IngestStatus.Skipped;
            run.Error = decision.Reason;
            run.FinishedAt = clock.GetUtcNow();
            db.IngestRuns.Add(run);
            await db.SaveChangesAsync(ct);
            log.LogWarning("Bỏ qua lấy hashtag trend: {Reason}", decision.Reason);
            return new HashtagTrendSummary(run.Id, run.Status, 0, 0, 0, 0, 0, decision.Reason);
        }

        // ---- 2. Ghi sổ trước khi tiêu tiền ----
        db.IngestRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            // ---- 3. Gọi actor (trần = max(ước tính × 1.5, mức tối thiểu)) ----
            var cap = Math.Max(O.MinChargeCapUsd, Math.Round(estimate * 1.5m, 2));
            var result = await source.FetchAsync(new HashtagTrendQuery(O.MaxHashtags, cap), ct);
            run.ApifyRunId = result.VendorRunId;
            run.DatasetId = result.DatasetId;
            run.CostUsd = result.CostUsd;
            var observedAt = clock.GetUtcNow();

            // ---- 4. Raw ----
            db.VendorPayloads.AddRange(result.RawItemsJson.Select(j => new VendorPayload
                { RunId = run.Id, Source = source.Name, PayloadJson = j, ObservedAt = observedAt }));

            var ok = result.Status == "SUCCEEDED";
            (int Added, int Updated, int Deactivated) counts = (0, 0, 0);
            // Run lỗi / rỗng → KHÔNG đụng seed: giữ seed tuần trước còn hơn tắt hết rồi không có gì để tìm
            if (ok && result.Items.Count > 0)
                counts = await UpsertSeedsAsync(HashtagTrendSelector.Select(result.Items, O.MaxHashtags), observedAt, ct);

            // ---- 7. Kết thúc ----
            run.ItemCount = result.Items.Count;
            run.Status = ok ? IngestStatus.Succeeded : IngestStatus.Failed;
            run.Error = ok
                ? (result.UnmappedCount > 0 ? $"{result.UnmappedCount} item không map được" : null)
                : $"Apify status {result.Status}";
            run.FinishedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);

            log.LogInformation("Hashtag trend xong: {Rows} hashtag → +{Added} seed mới, {Updated} cập nhật, {Off} tắt, ${Cost:0.0000}",
                result.Items.Count, counts.Added, counts.Updated, counts.Deactivated, result.CostUsd);
            return new HashtagTrendSummary(run.Id, run.Status, result.Items.Count,
                counts.Added, counts.Updated, counts.Deactivated, result.CostUsd, run.Error);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();                       // bỏ thay đổi dở dang
            run.Status = IngestStatus.Failed;
            run.Error = ex.Message;
            run.FinishedAt = clock.GetUtcNow();
            db.IngestRuns.Update(run);
            await db.SaveChangesAsync(CancellationToken.None);
            throw;                                          // Hangfire hiện đỏ trên dashboard
        }
    }

    /// <summary>Bước 5 + 6: ghi danh sách hashtag đã chọn vào core.seed.</summary>
    private async Task<(int Added, int Updated, int Deactivated)> UpsertSeedsAsync(
        IReadOnlyList<(HashtagTrendRow Row, int SeedRank)> picked, DateTimeOffset now, CancellationToken ct)
    {
        var names = picked.Select(p => p.Row.Name).ToList();
        // Unique index (kind, value) → mỗi hashtag chỉ có 1 dòng seed dù đến từ nguồn nào
        var existing = await db.Seeds
            .Where(s => s.Kind == SeedKind.Hashtag && names.Contains(s.Value))
            .ToDictionaryAsync(s => s.Value, ct);

        int added = 0, updated = 0;
        foreach (var (row, seedRank) in picked)
        {
            if (existing.TryGetValue(row.Name, out var seed))
            {
                // Seed tay giữ nguyên nguồn + hạng của người dùng; chỉ bật lại nếu đang tắt
                if (seed.Source != SeedSource.Manual)
                {
                    seed.Source = SeedSource.CreativeCenter;
                    seed.Rank = seedRank;
                }
                seed.IsActive = true;
                updated++;
            }
            else
            {
                db.Seeds.Add(new Seed
                {
                    Kind = SeedKind.Hashtag, Value = row.Name, Source = SeedSource.CreativeCenter,
                    Rank = seedRank, FirstSeen = now, IsActive = true,
                });
                added++;
            }
        }

        // Trend tuần trước đã rơi khỏi bảng → tắt (không xóa: video cũ vẫn nối được về seed qua video_source)
        var stale = await db.Seeds
            .Where(s => s.Source == SeedSource.CreativeCenter && s.IsActive && !names.Contains(s.Value))
            .ToListAsync(ct);
        foreach (var s in stale) s.IsActive = false;

        return (added, updated, stale.Count);
    }
}
