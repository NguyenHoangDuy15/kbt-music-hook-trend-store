using Hangfire;
using Microsoft.EntityFrameworkCore;
using TrendHub.Application.Media;
using TrendHub.Infrastructure.Jobs;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Api.Endpoints;

/// <summary>
/// Ảnh bìa cho frontend: &lt;img src="/api/media/covers/video/{id}"&gt;.
/// Có bản sao trong S3 → trả file (cache 7 ngày). Chưa chép → chuyển hướng tới link gốc TikTok (có thể đã hết hạn).
/// </summary>
public static class MediaEndpoints
{
    public static void MapMediaEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/media/covers/{kind}/{id}", async (string kind, string id, TrendHubDbContext db, IMediaStore store,
            HttpContext http, CancellationToken ct) =>
        {
            (string? key, string? url) = kind switch
            {
                "video" => await db.Videos.Where(v => v.VideoId == id)
                    .Select(v => new ValueTuple<string?, string?>(v.CoverKey, v.CoverUrl)).FirstOrDefaultAsync(ct),
                "sound" => await db.Sounds.Where(s => s.MusicId == id)
                    .Select(s => new ValueTuple<string?, string?>(s.CoverKey, s.CoverUrl)).FirstOrDefaultAsync(ct),
                _ => (null, null),
            };
            if (key is not null && await store.GetAsync(key, ct) is { } file)
            {
                // Ảnh bìa không đổi theo id → cho trình duyệt giữ 7 ngày, đỡ gọi lại
                http.Response.Headers.CacheControl = "public, max-age=604800";
                return Results.Stream(file.Content, file.ContentType);   // Results.Stream tự đóng stream khi gửi xong
            }
            return url is null ? Results.NotFound() : Results.Redirect(url);
        })
        .WithTags("Media")
        .WithSummary("Ảnh bìa video/nhạc (kind = video | sound): bản sao S3, chưa có thì chuyển tới link TikTok");

        // Chạy tay job chép ảnh bìa (chuỗi hằng tuần đã tự chạy sau job video). Miễn phí.
        app.MapPost("/api/media/covers/copy", (IBackgroundJobClient jobs) =>
        {
            var id = jobs.Enqueue<CoverCopyJob>(j => j.RunAsync(CancellationToken.None));
            return Results.Accepted($"/api/jobs/{id}", new IngestEndpoints.Enqueued(id));
        })
        .WithTags("Media")
        .Produces<IngestEndpoints.Enqueued>(StatusCodes.Status202Accepted)
        .WithSummary("Chép ảnh bìa chưa có về S3 (không gọi Apify, miễn phí)");
    }
}
