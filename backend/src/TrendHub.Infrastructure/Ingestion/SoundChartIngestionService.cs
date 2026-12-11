using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TrendHub.Application.Budget;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Domain.Raw;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Infrastructure.Ingestion;

/// <summary>Tóm tắt 1 lần nạp nhạc (Hangfire lưu lại, Bước 5 trả về cho nút bấm).</summary>
public sealed record SoundIngestSummary(
    long IngestRunId, IngestStatus Status, int Rows, int NewSounds, decimal CostUsd, string? Message);

/// <summary>
/// Luồng nạp bảng xếp hạng nhạc — dùng cho cả job hằng tuần lẫn nút bấm:
///   1. Ước tính chi phí → hỏi BudgetGuard (không đủ tiền → ghi run "Skipped" kèm lý do, dừng)
///   2. Ghi ingest_run (Running)
///   3. Gọi nguồn (Apify actor) với trần chi phí
///   4. Lưu JSON gốc → raw.vendor_payload
///   5. Upsert core.sound (không ghi đè giá trị cũ bằng null) + thêm core.sound_chart_entry
///   6. Cập nhật ingest_run: trạng thái, số dòng, chi phí thật
/// </summary>
public sealed class SoundChartIngestionService(
    TrendHubDbContext db, ISoundChartSource source, IBudgetGuard budget,
    TimeProvider clock, ILogger<SoundChartIngestionService> log)
{
    public async Task<SoundIngestSummary> RunAsync(IngestTrigger trigger, bool onlyNew, string requestedBy, CancellationToken ct)
    {
        var estimate = source.EstimateCostUsd(onlyNew);
        var bucket = BudgetPolicy.BucketFor(trigger, isSound: true);
        var run = new IngestRun
        {
            Source = "apify", Actor = source.Actor, Trigger = trigger, RequestedBy = requestedBy,
            ParamsJson = JsonSerializer.Serialize(new { source = source.Name, onlyNew, estimateUsd = estimate }),
            StartedAt = clock.GetUtcNow(), Status = IngestStatus.Running,
        };

        // ---- 1. Ngân sách ----
        var decision = await budget.CheckAsync(bucket, source.Actor, estimate, ct);
        if (!decision.Allowed)
        {
            run.Status = IngestStatus.Skipped;
            run.Error = decision.Reason;
            run.FinishedAt = clock.GetUtcNow();
            db.IngestRuns.Add(run);
            await db.SaveChangesAsync(ct);
            log.LogWarning("Bỏ qua lấy nhạc: {Reason}", decision.Reason);
            return new SoundIngestSummary(run.Id, run.Status, 0, 0, 0, decision.Reason);
        }

        // ---- 2. Ghi sổ trước khi tiêu tiền ----
        db.IngestRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            // ---- 3. Gọi nguồn (trần chi phí = ước tính x1.5 để không bị cắt ngang khi lệch ít) ----
            var result = await source.FetchAsync(new SoundChartQuery(onlyNew, Math.Round(estimate * 1.5m, 2)), ct);
            run.ApifyRunId = result.VendorRunId;
            run.DatasetId = result.DatasetId;
            run.CostUsd = result.CostUsd;

            var observedAt = clock.GetUtcNow();

            // ---- 4. Raw ----
            db.VendorPayloads.AddRange(result.RawItemsJson.Select(j => new VendorPayload
                { RunId = run.Id, Source = source.Name, PayloadJson = j, ObservedAt = observedAt }));

            // ---- 5. Chuẩn hóa ----
            var newSounds = await UpsertAsync(result.Items, run.Id, observedAt, ct);

            // ---- 6. Kết thúc ----
            run.ItemCount = result.Items.Count;
            run.Status = result.Status == "SUCCEEDED" ? IngestStatus.Succeeded : IngestStatus.Failed;
            run.Error = result.Status == "SUCCEEDED"
                ? (result.UnmappedCount > 0 ? $"{result.UnmappedCount} item không map được" : null)
                : $"Apify status {result.Status}";
            run.FinishedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);

            log.LogInformation("Nạp nhạc xong: {Rows} dòng chart, {New} bài mới, chi phí ${Cost:0.0000}",
                result.Items.Count, newSounds, result.CostUsd);
            return new SoundIngestSummary(run.Id, run.Status, result.Items.Count, newSounds, result.CostUsd, run.Error);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();                       // bỏ các thay đổi dở dang
            run.Status = IngestStatus.Failed;
            run.Error = ex.Message;
            run.FinishedAt = clock.GetUtcNow();
            db.IngestRuns.Update(run);
            await db.SaveChangesAsync(CancellationToken.None);
            throw;                                          // Hangfire hiện lỗi đỏ trên dashboard
        }
    }

    /// <summary>Upsert sound + thêm dòng chart. Trả về số bài lần đầu xuất hiện trong kho.</summary>
    private async Task<int> UpsertAsync(IReadOnlyList<SoundChartRow> rows, long runId, DateTimeOffset observedAt, CancellationToken ct)
    {
        var ids = rows.Select(r => r.MusicId).Distinct().ToList();
        var existing = await db.Sounds.Where(s => ids.Contains(s.MusicId)).ToDictionaryAsync(s => s.MusicId, ct);
        var created = 0;

        foreach (var r in rows)
        {
            if (!existing.TryGetValue(r.MusicId, out var s))
            {
                s = new Sound { MusicId = r.MusicId, FirstSeen = observedAt };
                db.Sounds.Add(s);
                existing[r.MusicId] = s;
                created++;
            }
            // "?? giữ giá trị cũ": nguồn lần này thiếu trường nào thì không xóa dữ liệu đã có
            s.Title = r.Title ?? s.Title;
            s.AuthorName = r.AuthorName ?? s.AuthorName;
            s.IsOriginal = r.IsOriginal ?? s.IsOriginal;
            s.IsCommerceMusic = r.IsCommerceMusic ?? s.IsCommerceMusic;
            s.HasCommerceRight = r.HasCommerceRight ?? s.HasCommerceRight;
            s.DurationS = r.DurationS ?? s.DurationS;
            s.CoverUrl = r.CoverUrl ?? s.CoverUrl;
            s.SpotifyId = r.SpotifyId ?? s.SpotifyId;
            s.AppleId = r.AppleId ?? s.AppleId;
            s.LastSeen = observedAt;

            db.SoundChartEntries.Add(new SoundChartEntry
            {
                Chart = r.Chart, ObservedAt = observedAt, Rank = r.Rank, PrevRank = r.PrevRank,
                RankChange = r.RankChange, IsNew = r.IsNew, UsageCount = r.UsageCount, UsageGain = r.UsageGain,
                MusicId = r.MusicId, RunId = runId,
            });
        }
        return created;
    }
}
