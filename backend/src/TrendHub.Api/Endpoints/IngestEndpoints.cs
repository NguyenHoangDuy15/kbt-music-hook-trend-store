using Hangfire;
using TrendHub.Application.Budget;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Infrastructure.Ingestion;
using TrendHub.Infrastructure.Jobs;

namespace TrendHub.Api.Endpoints;

/// <summary>
/// Thao tác vận hành với job lấy dữ liệu. Api KHÔNG tự chạy job: chỉ đẩy vào hàng đợi Hangfire,
/// Worker nhặt và chạy (xem tiến độ ở /hangfire).
/// </summary>
public static class IngestEndpoints
{
    public record Enqueued(string JobId);
    public record CollectRequest(string Kind, string Value);
    public record CollectAccepted(string JobId, decimal EstimateUsd);
    public record Refused(string Reason, DateTimeOffset? NextAllowedAt);

    public static void MapIngestEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/ingest").WithTags("Ingest");

        // Khi nào dùng: job video báo lỗi (vd hết giờ chờ) nhưng run trên Apify vẫn chạy xong và ĐÃ tính tiền.
        // Nhập lại dataset của run đó → không phải chạy lại actor, không tốn thêm tiền.
        g.MapPost("/videos/import", (string apifyRunId, long? ingestRunId, IBackgroundJobClient jobs) =>
        {
            if (string.IsNullOrWhiteSpace(apifyRunId))
                return Results.BadRequest(new { error = "Thiếu apifyRunId" });
            var id = jobs.Enqueue<VideoCollectJob>(j =>
                j.ImportAsync(apifyRunId.Trim(), ingestRunId, "api-import", CancellationToken.None));
            return Results.Accepted($"/hangfire/jobs/details/{id}", new Enqueued(id));
        })
        .WithSummary("Nhập lại kết quả 1 run video Apify đã chạy (không tốn tiền)");

        // ---- Nút "Lấy thêm video" cho 1 hashtag / từ khóa / sound ----
        app.MapPost("/api/collect", async (CollectRequest req, IBudgetGuard budget, IVideoSource source,
            VideoCollectPlanner planner, IBackgroundJobClient jobs, JobStorage storage, CancellationToken ct) =>
        {
            if (!Enum.TryParse<SeedKind>(req.Kind, true, out var kind) || string.IsNullOrWhiteSpace(req.Value)
                || req.Value.Length > 100)
                return Results.BadRequest(new { error = "kind phải là hashtag | keyword | sound, value 1–100 ký tự" });
            if (HangfireJobs.IsPending<VideoCollectJob>(storage, _ => true))
                return Results.Conflict(new Refused("Đang có một lần lấy video chưa xong", null));

            // Ước tính bằng đúng kế hoạch job sẽ chạy (BuildManualAsync chỉ đọc DB, chưa tiêu tiền)
            var plan = await planner.BuildManualAsync(kind, req.Value, ct);
            var estimate = source.EstimateCostUsd(plan.Query.MaxItems);
            var decision = await budget.CheckAsync(BudgetBucket.ManualVideos, source.Actor, estimate, ct);
            if (!decision.Allowed)
                return Results.Conflict(new Refused(decision.Reason ?? "Không đủ ngân sách", decision.NextAllowedAt));

            var id = jobs.Enqueue<VideoCollectJob>(j => j.RunManualAsync(kind, req.Value.Trim(), "api", CancellationToken.None));
            return Results.Accepted($"/api/jobs/{id}", new CollectAccepted(id, estimate));
        })
        .WithTags("Ingest")
        .Produces<CollectAccepted>(StatusCodes.Status202Accepted)
        .Produces<Refused>(StatusCodes.Status409Conflict)
        .WithSummary("Lấy thêm ~100 video cho 1 hashtag / từ khóa / sound (trần $0.25/tháng)");

        // Theo dõi job vừa bấm: Enqueued → Processing → Succeeded (kèm kết quả) / Failed (kèm lỗi)
        app.MapGet("/api/jobs/{id}", (string id, JobStorage storage) =>
            HangfireJobs.Get(storage, id) is { } s ? Results.Ok(s) : Results.NotFound())
        .WithTags("Ingest")
        .WithSummary("Trạng thái + kết quả 1 job (vd {newSounds, costUsd})");
    }
}
