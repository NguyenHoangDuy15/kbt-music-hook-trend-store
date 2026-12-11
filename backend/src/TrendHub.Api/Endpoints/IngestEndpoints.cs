using Hangfire;
using TrendHub.Infrastructure.Jobs;

namespace TrendHub.Api.Endpoints;

/// <summary>
/// Thao tác vận hành với job lấy dữ liệu. Api KHÔNG tự chạy job: chỉ đẩy vào hàng đợi Hangfire,
/// Worker nhặt và chạy (xem tiến độ ở /hangfire).
/// </summary>
public static class IngestEndpoints
{
    public record Enqueued(string JobId);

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
    }
}
