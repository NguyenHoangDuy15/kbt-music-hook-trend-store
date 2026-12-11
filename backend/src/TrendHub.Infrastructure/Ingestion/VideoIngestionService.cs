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

/// <summary>Tóm tắt 1 lần nạp video.</summary>
public sealed record VideoIngestSummary(
    long IngestRunId, IngestStatus Status, int Rows, int Kept, int NewVideos, int TooOld, decimal CostUsd, string? Message);

/// <summary>
/// Luồng nạp video — cùng khuôn với nạp nhạc:
///   0. Có run bị bỏ dở (Worker chết giữa chừng)? → nối lại run đó, không gọi actor mới
///   1. Ước tính chi phí theo maxItems → BudgetGuard (từ chối → run "Skipped", không gọi Apify)
///   2. Ghi ingest_run (Running) TRƯỚC khi tiêu tiền
///   3. Bắt đầu actor (trần tiền + trần số dòng), LƯU run id ngay, rồi chờ xong
///   4. Lưu JSON gốc → raw.vendor_payload (kể cả video cũ / dòng không phải video)
///   5. Lọc: video cũ hơn KeepMaxAgeDays không vào core; trùng trong cùng run chỉ giữ 1
///   6. Upsert author, video (KHÔNG nhân đôi khi thấy lại), hashtag; thêm snapshot + video_source
///   7. Cập nhật ingest_run
/// Có thêm ImportAsync: nhập lại 1 run Apify đã trả tiền mà lần trước nạp hỏng.
/// </summary>
public sealed class VideoIngestionService(
    TrendHubDbContext db, IVideoSource source, IBudgetGuard budget, IOptions<ApifyOptions> options,
    TimeProvider clock, ILogger<VideoIngestionService> log)
{
    private const int Chunk = 1000;   // số id mỗi lần hỏi DB "video nào đã có" (tránh câu IN quá dài)
    /// <summary>Run Apify chỉ giữ dataset vài ngày; run bỏ dở quá 24h thì không nối lại nữa.</summary>
    private const int OrphanMaxAgeHours = 24;

    public async Task<VideoIngestSummary> RunAsync(IngestTrigger trigger, VideoCollectPlan plan, string requestedBy, CancellationToken ct)
    {
        // ---- 0. Có run bị BỎ DỞ không? → nối lại, không trả tiền lần 2 ----
        // Hangfire tự chạy lại job đang dở khi Worker khởi động lại (AutomaticRetry=0 KHÔNG chặn được
        // trường hợp này — gặp thật 11/12/2026). Job video không bao giờ chạy song song
        // (DisableConcurrentExecution), nên 1 dòng "Running" đã có apify_run_id = chắc chắn bị bỏ dở.
        var orphan = await db.IngestRuns
            .Where(r => r.Actor == source.Actor && r.Status == IngestStatus.Running && r.ApifyRunId != null
                        && r.StartedAt >= clock.GetUtcNow().AddHours(-OrphanMaxAgeHours))
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefaultAsync(ct);
        if (orphan is not null)
        {
            log.LogWarning("ingest_run {RunId} bị bỏ dở (Apify run {ApifyRunId}) → nối lại thay vì chạy actor mới",
                orphan.Id, orphan.ApifyRunId);
            return await ImportAsync(orphan.ApifyRunId!, orphan.Id, plan, requestedBy, ct);
        }

        var estimate = source.EstimateCostUsd(plan.Query.MaxItems);
        var query = plan.Query with { MaxChargeUsd = source.ChargeCapUsd(estimate) };
        var run = new IngestRun
        {
            Source = "apify", Actor = source.Actor, Trigger = trigger, RequestedBy = requestedBy,
            ParamsJson = JsonSerializer.Serialize(new { source = source.Name, estimateUsd = estimate, query }),
            StartedAt = clock.GetUtcNow(), Status = IngestStatus.Running,
        };

        // ---- 1. Không có gì để tìm / ngân sách ----
        string? skipReason = query.IsEmpty ? "Không có seed, nhạc hot hay feed nào để tìm video" : null;
        if (skipReason is null)
        {
            var decision = await budget.CheckAsync(BudgetPolicy.BucketFor(trigger, isSound: false), source.Actor, estimate, ct);
            if (!decision.Allowed) skipReason = decision.Reason;
        }
        if (skipReason is not null)
        {
            run.Status = IngestStatus.Skipped;
            run.Error = skipReason;
            run.FinishedAt = clock.GetUtcNow();
            db.IngestRuns.Add(run);
            await db.SaveChangesAsync(ct);
            log.LogWarning("Bỏ qua lấy video: {Reason}", skipReason);
            return new VideoIngestSummary(run.Id, run.Status, 0, 0, 0, 0, 0, skipReason);
        }

        // ---- 2. Ghi sổ trước khi tiêu tiền ----
        db.IngestRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            // ---- 3. Bắt đầu run → LƯU run id NGAY (trước khi chờ) ----
            // Worker chết / hết giờ chờ giữa chừng thì ingest_run vẫn giữ id run đã trả tiền
            // → nhập lại bằng ImportAsync, không phải chạy (và trả tiền) lần nữa.
            run.ApifyRunId = await source.StartAsync(query, ct);
            await db.SaveChangesAsync(ct);

            var result = await source.CollectAsync(run.ApifyRunId, ct);
            return await IngestResultAsync(run, plan, result, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await MarkFailedAsync(run, ex);
            throw;
        }
    }

    /// <summary>
    /// NHẬP LẠI kết quả của 1 run Apify đã có — không gọi actor mới, không tốn tiền.
    /// Dùng khi job trước bị lỗi SAU khi run đã chạy (hết giờ chờ, Worker tắt, lỗi DB...).
    /// </summary>
    /// <param name="apifyRunId">Id run trên Apify (cột raw.ingest_run.apify_run_id hoặc trang Runs của Apify).</param>
    /// <param name="ingestRunId">ingest_run cũ (status Failed) để ghi đè kết quả; null = tạo dòng mới.</param>
    public async Task<VideoIngestSummary> ImportAsync(string apifyRunId, long? ingestRunId, VideoCollectPlan plan,
        string requestedBy, CancellationToken ct)
    {
        var run = ingestRunId is { } id
            ? await db.IngestRuns.SingleAsync(r => r.Id == id, ct)
            : null;
        if (run is null)
        {
            run = new IngestRun
            {
                Source = "apify", Actor = source.Actor, Trigger = IngestTrigger.Weekly, RequestedBy = requestedBy,
                ParamsJson = JsonSerializer.Serialize(new { source = source.Name, importOf = apifyRunId }),
                StartedAt = clock.GetUtcNow(), Status = IngestStatus.Running,
            };
            db.IngestRuns.Add(run);
        }
        else if (run.Status == IngestStatus.Succeeded)
            throw new InvalidOperationException($"ingest_run {run.Id} đã Succeeded — nhập lại sẽ nhân đôi snapshot");

        // Dữ liệu dở dang của lần trước (nếu có) bị xóa để không nhân đôi raw/snapshot/video_source
        if (run.Id != 0)
        {
            await db.VendorPayloads.Where(x => x.RunId == run.Id).ExecuteDeleteAsync(ct);
            await db.VideoSnapshots.Where(x => x.RunId == run.Id).ExecuteDeleteAsync(ct);
            await db.VideoSources.Where(x => x.RunId == run.Id).ExecuteDeleteAsync(ct);
        }
        run.ApifyRunId = apifyRunId;
        run.Status = IngestStatus.Running;
        run.Error = null;
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await source.CollectAsync(apifyRunId, ct);
            log.LogInformation("Nhập lại run {ApifyRunId} vào ingest_run {RunId}", apifyRunId, run.Id);
            return await IngestResultAsync(run, plan, result, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await MarkFailedAsync(run, ex);
            throw;
        }
    }

    /// <summary>Bước 4–7: lưu raw → lọc → upsert → đóng ingest_run. Dùng chung cho RunAsync và ImportAsync.</summary>
    private async Task<VideoIngestSummary> IngestResultAsync(IngestRun run, VideoCollectPlan plan,
        SourceRunResult<VideoRow> result, CancellationToken ct)
    {
        run.DatasetId = result.DatasetId;
        run.CostUsd = result.CostUsd;     // chi phí THẬT Apify báo (BudgetGuard cộng cột này)
        var observedAt = clock.GetUtcNow();

        // ---- 4. Raw: giữ MỌI dòng, kể cả video cũ / dòng "sound" — sửa parser sau không tốn tiền ----
        db.VendorPayloads.AddRange(result.RawItemsJson.Select(j => new VendorPayload
            { RunId = run.Id, Source = source.Name, PayloadJson = j, ObservedAt = observedAt }));

        // ---- 5. Lọc ----
        // Feed/sound không lọc được theo ngày phía TikTok → tự lọc: cũ hơn KeepMaxAgeDays thì bỏ.
        // CreatedAt null (thiếu dữ liệu) thì GIỮ, vì không chắc là cũ.
        var cutoff = observedAt.AddDays(-options.Value.VideoActor.KeepMaxAgeDays);
        var fresh = result.Items.Where(r => r.CreatedAt is null || r.CreatedAt >= cutoff).ToList();
        var tooOld = result.Items.Count - fresh.Count;
        // 1 video có thể tới từ nhiều kênh trong cùng run (vd vừa ở feed vừa ở search) → giữ dòng đầu
        var unique = fresh.GroupBy(r => r.VideoId).Select(g => g.First()).ToList();

        // ---- 6. Chuẩn hóa ----
        await UpsertAuthorsAsync(unique, observedAt, ct);
        await UpsertSoundsAsync(unique, observedAt, ct);
        var newVideos = await UpsertVideosAsync(unique, plan, run.Id, observedAt, ct);

        // ---- 7. Kết thúc ----
        run.ItemCount = result.Items.Count;
        run.Status = result.Status == "SUCCEEDED" ? IngestStatus.Succeeded : IngestStatus.Failed;
        run.Error = result.Status == "SUCCEEDED"
            ? (result.UnmappedCount > 0 ? $"{result.UnmappedCount} item không map được" : null)
            : $"Apify status {result.Status}";
        run.FinishedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);

        log.LogInformation("Nạp video xong: {Rows} video, giữ {Kept} ({New} mới), bỏ {Old} video cũ, chi phí ${Cost:0.0000}",
            result.Items.Count, unique.Count, newVideos, tooOld, result.CostUsd);
        return new VideoIngestSummary(run.Id, run.Status, result.Items.Count, unique.Count, newVideos, tooOld,
            result.CostUsd, run.Error);
    }

    /// <summary>Lỗi giữa chừng: bỏ thay đổi dở dang, đánh dấu Failed (GIỮ apify_run_id để nhập lại).</summary>
    private async Task MarkFailedAsync(IngestRun run, Exception ex)
    {
        var apifyRunId = run.ApifyRunId;
        db.ChangeTracker.Clear();
        run.ApifyRunId = apifyRunId;
        run.Status = IngestStatus.Failed;
        run.Error = ex.Message;
        run.FinishedAt = clock.GetUtcNow();
        db.IngestRuns.Update(run);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>
    /// Ghi bài nhạc mà video dùng vào core.sound (Bước 5). Trước đây chỉ job chart ghi sound → 338/346 bài
    /// trong video không có tên. Dữ liệu chart (đầy đủ hơn: cờ thương mại, Spotify...) được ƯU TIÊN:
    /// ở đây chỉ điền ô còn trống (??=), không ghi đè.
    /// </summary>
    private async Task UpsertSoundsAsync(List<VideoRow> rows, DateTimeOffset now, CancellationToken ct)
    {
        var byId = rows.Where(r => r.MusicId is not null).GroupBy(r => r.MusicId!).ToDictionary(g => g.Key, g => g.First());
        foreach (var ids in byId.Keys.Chunk(Chunk))
        {
            var existing = await db.Sounds.Where(s => ids.Contains(s.MusicId)).ToDictionaryAsync(s => s.MusicId, ct);
            foreach (var id in ids)
            {
                var r = byId[id];
                if (!existing.TryGetValue(id, out var s))
                {
                    s = new Sound { MusicId = id, FirstSeen = now };
                    db.Sounds.Add(s);
                }
                s.Title ??= r.MusicTitle;
                s.AuthorName ??= r.MusicAuthor;
                s.DurationS ??= r.MusicDurationS;
                s.IsOriginal ??= r.MusicOriginal;
                s.LastSeen = now;
            }
        }
    }

    private async Task UpsertAuthorsAsync(List<VideoRow> rows, DateTimeOffset now, CancellationToken ct)
    {
        var byId = rows.Where(r => r.AuthorId is not null).GroupBy(r => r.AuthorId!).ToDictionary(g => g.Key, g => g.First());
        foreach (var ids in byId.Keys.Chunk(Chunk))
        {
            var existing = await db.Authors.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
            foreach (var id in ids)
            {
                var r = byId[id];
                if (!existing.TryGetValue(id, out var a))
                {
                    a = new Author { Id = id };
                    db.Authors.Add(a);
                }
                a.UniqueId = r.AuthorHandle ?? a.UniqueId;
                a.Nickname = r.AuthorNickname ?? a.Nickname;
                a.Verified = r.AuthorVerified ?? a.Verified;
                a.UpdatedAt = now;
            }
        }
    }

    /// <summary>Upsert video + hashtag, thêm snapshot và video_source. Trả về số video lần đầu thấy.</summary>
    private async Task<int> UpsertVideosAsync(List<VideoRow> rows, VideoCollectPlan plan, long runId,
        DateTimeOffset now, CancellationToken ct)
    {
        var created = 0;
        foreach (var chunk in rows.Chunk(Chunk))
        {
            var ids = chunk.Select(r => r.VideoId).ToList();
            var existing = await db.Videos.Where(v => ids.Contains(v.VideoId)).ToDictionaryAsync(v => v.VideoId, ct);
            var existingTags = (await db.VideoHashtags.Where(h => ids.Contains(h.VideoId))
                .Select(h => new { h.VideoId, h.Tag }).ToListAsync(ct))
                .Select(h => (h.VideoId, h.Tag)).ToHashSet();

            foreach (var r in chunk)
            {
                if (!existing.TryGetValue(r.VideoId, out var v))
                {
                    v = new Video { VideoId = r.VideoId, Url = r.Url, FirstSeenAt = now, UsConfidence = UsConfidence.Medium };
                    db.Videos.Add(v);
                    created++;
                }
                // "?? giữ giá trị cũ": lần này thiếu trường nào thì không xóa dữ liệu đã có
                v.Url = r.Url;
                v.AuthorId = r.AuthorId ?? v.AuthorId;
                v.Caption = r.Caption ?? v.Caption;
                v.DurationS = r.DurationS ?? v.DurationS;
                v.CreatedAtTiktok = r.CreatedAt ?? v.CreatedAtTiktok;
                v.MusicId = r.MusicId ?? v.MusicId;
                v.CoverUrl = r.CoverUrl ?? v.CoverUrl;
                v.PlayUrl = r.PlayUrl ?? v.PlayUrl;   // link MP4 mới nhất (Bước 7)
                // Cờ chỉ BẬT thêm, không tự tắt: 1 lần thấy là quảng cáo/thương mại thì giữ cờ
                v.IsAd |= r.IsAd;
                v.IsPhoto |= r.IsPhoto;
                v.IsBranded |= r.IsBranded;
                v.LastSeenAt = now;

                foreach (var tag in r.Hashtags)
                    if (existingTags.Add((r.VideoId, tag)))
                        db.VideoHashtags.Add(new VideoHashtag { VideoId = r.VideoId, Tag = tag });

                db.VideoSnapshots.Add(new VideoSnapshot
                {
                    VideoId = r.VideoId, ObservedAt = now, RunId = runId,
                    Plays = r.Plays, Likes = r.Likes, Comments = r.Comments, Shares = r.Shares, Saves = r.Saves,
                });

                long? seedId = r.SeedValue is { } sv && plan.SeedIds.TryGetValue(VideoCollectPlan.Key(r.Channel, sv), out var sid)
                    ? sid : null;
                db.VideoSources.Add(new VideoSource
                {
                    VideoId = r.VideoId, Source = source.Name, SeedId = seedId, Channel = r.Channel,
                    RunId = runId, ObservedAt = now,
                });
            }
        }
        return created;
    }
}
