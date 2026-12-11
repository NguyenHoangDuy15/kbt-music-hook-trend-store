using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace TrendHub.Api.Security;

/// <summary>
/// Cấu hình khóa API (section "Auth"). Trên server đặt bằng biến môi trường, ví dụ:
///   Auth__Enabled=true
///   Auth__Keys__0__Name=admin        Auth__Keys__0__Key=...   Auth__Keys__0__Role=admin
///   Auth__Keys__1__Name=he-thong-x   Auth__Keys__1__Key=...   Auth__Keys__1__Role=read
/// Mỗi người / hệ thống 1 khóa riêng → thu hồi 1 khóa không ảnh hưởng ai khác.
/// Local (Enabled=false): không cần khóa, giữ nguyên cách làm việc từ Bước 1–8.
/// </summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";
    public bool Enabled { get; set; }
    public List<ApiKeyEntry> Keys { get; set; } = [];
    /// <summary>Số request tối đa mỗi phút cho 1 khóa (chống hệ thống ngoài gọi dồn dập làm chậm DB).</summary>
    public int RequestsPerMinute { get; set; } = 120;
    /// <summary>Đặt true khi web chạy qua HTTPS (Cloudflare Tunnel) → cookie chỉ gửi qua HTTPS.</summary>
    public bool SecureCookie { get; set; }
}

public sealed class ApiKeyEntry
{
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
    /// <summary>"read" = chỉ GET; "admin" = mọi thứ (nút tốn tiền, dashboard Hangfire).</summary>
    public string Role { get; set; } = ApiRoles.Read;
}

public static class ApiRoles
{
    public const string Read = "read";
    public const string Admin = "admin";
}

/// <summary>Ai đang gọi (gắn vào HttpContext.Items để log và giới hạn tần suất theo từng khóa).</summary>
public sealed record ApiCaller(string Name, string Role)
{
    public bool IsAdmin => Role == ApiRoles.Admin;
}

/// <summary>So khóa an toàn: so hash SHA-256 với thời gian cố định → không đoán dần khóa qua thời gian phản hồi.</summary>
public sealed class ApiKeyStore(IOptions<AuthOptions> options)
{
    private readonly (byte[] Hash, ApiCaller Caller)[] _keys = options.Value.Keys
        .Where(k => !string.IsNullOrWhiteSpace(k.Key))
        .Select(k => (Hash(k.Key), new ApiCaller(k.Name, k.Role == ApiRoles.Admin ? ApiRoles.Admin : ApiRoles.Read)))
        .ToArray();

    public bool Enabled => options.Value.Enabled;
    public bool HasKeys => _keys.Length > 0;

    public ApiCaller? Find(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var h = Hash(key.Trim());
        ApiCaller? found = null;
        // Duyệt hết (không dừng sớm) để thời gian như nhau dù khóa đúng hay sai
        foreach (var (hash, caller) in _keys)
            if (CryptographicOperations.FixedTimeEquals(hash, h)) found = caller;
        return found;
    }

    private static byte[] Hash(string s) => SHA256.HashData(Encoding.UTF8.GetBytes(s));
}

/// <summary>
/// Cổng kiểm tra khóa cho /api/* và /hangfire. Không chặn: /health, /api/auth/*, tài liệu API (/openapi, /scalar)
/// và file web tĩnh (trang web tự gọi /api/auth/login khi gặp 401).
/// Khóa lấy từ header X-Api-Key (hệ thống khác) hoặc cookie trendhub_key (trình duyệt — thẻ &lt;img&gt; không gửi header được).
/// </summary>
public sealed class ApiKeyMiddleware(RequestDelegate next, ApiKeyStore store, ILogger<ApiKeyMiddleware> log)
{
    public const string Header = "X-Api-Key";
    public const string Cookie = "trendhub_key";

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path;
        var guarded = path.StartsWithSegments("/api") || path.StartsWithSegments("/hangfire");
        if (!store.Enabled || !guarded || path.StartsWithSegments("/api/auth"))
        {
            await next(ctx);
            return;
        }

        var key = ctx.Request.Headers[Header].FirstOrDefault() ?? ctx.Request.Cookies[Cookie];
        var caller = store.Find(key);
        if (caller is null)
        {
            await Deny(ctx, StatusCodes.Status401Unauthorized, "Thiếu hoặc sai khóa API (header X-Api-Key).");
            return;
        }

        // Khóa "read" chỉ được đọc. Dashboard Hangfire có nút Trigger/Delete → chỉ admin.
        var write = !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method);
        if (!caller.IsAdmin && (write || path.StartsWithSegments("/hangfire")))
        {
            await Deny(ctx, StatusCodes.Status403Forbidden, "Khóa này chỉ có quyền đọc (read).");
            return;
        }

        ctx.Items[nameof(ApiCaller)] = caller;
        // Ghi TÊN khóa (không bao giờ ghi giá trị khóa) cho thao tác ghi → biết ai đã bấm nút tốn tiền
        if (write) log.LogInformation("{Caller} gọi {Method} {Path}", caller.Name, ctx.Request.Method, path);
        await next(ctx);
    }

    private static Task Deny(HttpContext ctx, int status, string error)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(new { error });
    }
}

public static class ApiKeyExtensions
{
    public static ApiCaller? Caller(this HttpContext ctx) => ctx.Items[nameof(ApiCaller)] as ApiCaller;
}
