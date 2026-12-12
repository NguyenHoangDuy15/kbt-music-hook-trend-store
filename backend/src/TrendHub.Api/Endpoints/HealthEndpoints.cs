using Npgsql;

namespace TrendHub.Api.Endpoints;

/// <summary>
/// GET /health: kiểm tra sống (không cần khóa API). Docker healthcheck và người vận hành gọi để biết
/// Api chạy, kết nối được DB, đúng user (trendhub_app), có extension vector + pg_trgm.
/// </summary>
public static class HealthEndpoints
{
    public record HealthResponse(string Status, string Database, string User, string ServerVersion, string[] Extensions);

    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        // Kiểm tra nhanh: API sống + kết nối được DB + đang dùng đúng user (trendhub_app) + có pgvector
        app.MapGet("/health", async (NpgsqlDataSource db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = new NpgsqlCommand(
                """
                select current_database(), current_user, current_setting('server_version'),
                       array(select extname || ' ' || extversion from pg_extension order by extname)
                """, conn);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            return Results.Ok(new HealthResponse("ok", r.GetString(0), r.GetString(1), r.GetString(2),
                r.GetFieldValue<string[]>(3)));
        })
        .WithName("GetHealth")
        .WithTags("System");
    }
}
