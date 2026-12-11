using Microsoft.Extensions.Options;
using TrendHub.Api.Security;

namespace TrendHub.Api.Endpoints;

/// <summary>
/// Đăng nhập cho trang web: dán khóa 1 lần → server đặt cookie HttpOnly (JavaScript không đọc được → an toàn hơn
/// lưu khóa trong localStorage). Hệ thống khác KHÔNG cần các endpoint này: gửi thẳng header X-Api-Key.
/// </summary>
public static class AuthEndpoints
{
    public record LoginRequest(string Key);
    /// <summary>Enabled=false (máy local) → web không cần đăng nhập.</summary>
    public record AuthState(bool Enabled, bool LoggedIn, string? Name, string? Role);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Auth");

        g.MapGet("/me", (HttpContext ctx, ApiKeyStore store) =>
        {
            if (!store.Enabled) return new AuthState(false, true, null, null);
            var c = store.Find(ctx.Request.Headers[ApiKeyMiddleware.Header].FirstOrDefault() ?? ctx.Request.Cookies[ApiKeyMiddleware.Cookie]);
            return new AuthState(true, c is not null, c?.Name, c?.Role);
        })
        .WithSummary("Trạng thái đăng nhập của trình duyệt hiện tại");

        g.MapPost("/login", async (LoginRequest req, HttpContext ctx, ApiKeyStore store, IOptions<AuthOptions> o) =>
        {
            var c = store.Find(req.Key);
            if (c is null)
            {
                await Task.Delay(500);   // làm chậm việc thử khóa hàng loạt
                return Results.Json(new { error = "Khóa không đúng." }, statusCode: StatusCodes.Status401Unauthorized);
            }
            ctx.Response.Cookies.Append(ApiKeyMiddleware.Cookie, req.Key.Trim(), new CookieOptions
            {
                HttpOnly = true,
                Secure = o.Value.SecureCookie,
                SameSite = SameSiteMode.Strict,   // trang web khác không mượn được cookie để gọi API
                MaxAge = TimeSpan.FromDays(30),
                Path = "/",
            });
            return Results.Ok(new AuthState(true, true, c.Name, c.Role));
        })
        .WithSummary("Đăng nhập web bằng khóa API (đặt cookie 30 ngày)");

        g.MapPost("/logout", (HttpContext ctx) =>
        {
            ctx.Response.Cookies.Delete(ApiKeyMiddleware.Cookie, new CookieOptions { Path = "/" });
            return Results.NoContent();
        })
        .WithSummary("Đăng xuất web (xóa cookie)");
    }
}
