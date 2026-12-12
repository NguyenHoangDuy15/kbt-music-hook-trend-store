using Hangfire;
using Microsoft.Extensions.Options;
using TrendHub.Application.Budget;
using TrendHub.Application.Ingestion;
using TrendHub.Domain;
using TrendHub.Infrastructure.Apify;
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
    public record CollectAccepted(string JobId, string ScoreJobId, decimal EstimateUsd);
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
        // Xem trước (không chạy gì, không tốn tiền): khóa nút + hiện ước tính trước khi bấm
        app.MapGet("/api/collect/check", async (string? kind, string? value, IBudgetGuard budget, IVideoSource source,
            VideoCollectPlanner planner, JobStorage storage, IOptions<ApifyOptions> apify, CancellationToken ct) =>
        {
            // Chưa nhập gì → ước tính với 1 từ khóa bất kỳ (mọi loại đều xin ManualItems video, cùng giá)
            var k = Enum.TryParse<SeedKind>(kind, true, out var parsed) ? parsed : SeedKind.Keyword;
            return await CheckCollectAsync(k, string.IsNullOrWhiteSpace(value) ? "preview" : value.Trim(),
                budget, source, planner, storage, apify.Value, ct);
        })
        .WithTags("Ingest")
        .WithSummary("Nút \"Lấy thêm video\" bấm được không, chi phí ước tính (không chạy gì)");

        app.MapPost("/api/collect", async (CollectRequest req, IBudgetGuard budget, IVideoSource source,
            VideoCollectPlanner planner, IBackgroundJobClient jobs, JobStorage storage, IOptions<ApifyOptions> apify,
            CancellationToken ct) =>
        {
            if (!Enum.TryParse<SeedKind>(req.Kind, true, out var kind) || string.IsNullOrWhiteSpace(req.Value)
                || req.Value.Length > 100)
                return Results.BadRequest(new { error = "kind phải là hashtag | keyword | sound, value 1–100 ký tự" });
            var check = await CheckCollectAsync(kind, req.Value.Trim(), budget, source, planner, storage, apify.Value, ct);
            if (!check.Allowed)
                return Results.Conflict(new Refused(check.Reason ?? "Không đủ ngân sách", check.NextAllowedAt));
            var estimate = check.EstimateUsd;

            var id = jobs.Enqueue<VideoCollectJob>(j => j.RunManualAsync(kind, req.Value.Trim(), "api", CancellationToken.None));
            // Bảng video đọc từ điểm tuần → phải chấm lại thì video mới hiện. Rồi tính lại nhạc hot (số video
            // dùng bài thay đổi) + chép ảnh bìa. Cả 3 đều miễn phí.
            var score = jobs.ContinueJobWith<ScoreJob>(id, j => j.RunAsync(null, CancellationToken.None));
            jobs.ContinueJobWith<WeeklyHotSoundJob>(score, j => j.RunAsync(null, CancellationToken.None));
            jobs.ContinueJobWith<CoverCopyJob>(id, j => j.RunAsync(CancellationToken.None), JobContinuationOptions.OnAnyFinishedState);
            return Results.Accepted($"/api/jobs/{id}", new CollectAccepted(id, score, estimate));
        })
        .WithTags("Ingest")
        .Produces<CollectAccepted>(StatusCodes.Status202Accepted)
        .Produces<Refused>(StatusCodes.Status409Conflict)
        .WithSummary("Lấy thêm ~100 video cho 1 hashtag / từ khóa / sound (trần $0.25/tháng)");

        // Theo dõi job vừa bấm: Enqueued → Processing → Succeeded (kèm kết quả) / Failed (kèm lỗi)
        app.MapGet("/api/jobs/{id}", (string id, JobStorage storage) =>
            HangfireJobs.Get(storage, id) is { } s ? Results.Ok(s) : Results.NotFound())
        .WithTags("Ingest")
        .Produces<HangfireJobs.JobStatus>()
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Trạng thái + kết quả 1 job (vd {newSounds, costUsd})");
    }

    private static async Task<SoundEndpoints.ActionCheck> CheckCollectAsync(SeedKind kind, string value, IBudgetGuard budget,
        IVideoSource source, VideoCollectPlanner planner, JobStorage storage, ApifyOptions apify, CancellationToken ct)
    {
        if (!apify.VideoActor.Enabled)
            return new SoundEndpoints.ActionCheck(false, "Lấy video đang tạm tắt (chỉ lấy nhạc + hashtag)", null, 0m);
        // Ước tính bằng đúng kế hoạch job sẽ chạy (BuildManualAsync chỉ đọc DB, chưa tiêu tiền)
        var plan = await planner.BuildManualAsync(kind, value, ct);
        var estimate = source.EstimateCostUsd(plan.Query.MaxItems);
        if (HangfireJobs.IsPending<VideoCollectJob>(storage, _ => true))
            return new SoundEndpoints.ActionCheck(false, "Đang có một lần lấy video chưa xong", null, estimate);
        var decision = await budget.CheckAsync(BudgetBucket.ManualVideos, source.Actor, estimate, ct);
        return new SoundEndpoints.ActionCheck(decision.Allowed, decision.Reason, decision.NextAllowedAt, estimate);
    }
}
