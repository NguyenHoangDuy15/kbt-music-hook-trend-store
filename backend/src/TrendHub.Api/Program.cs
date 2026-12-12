using System.Threading.RateLimiting;
using Hangfire;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.HttpOverrides;
using Scalar.AspNetCore;
using TrendHub.Api.Endpoints;
using TrendHub.Api.Security;
using TrendHub.Infrastructure;

// TrendHub.Api: web server HTTP. Phục vụ REST API (/api/*), tài liệu (/openapi, /scalar), dashboard job (/hangfire)
// và — trong bản Docker — cả web React đã build (wwwroot). Không chạy job: chỉ đẩy job vào hàng đợi cho Worker.
// Thứ tự middleware quan trọng: forwarded headers → file tĩnh → khóa API → giới hạn tần suất → endpoint.
var builder = WebApplication.CreateBuilder(args);

// Lúc BUILD, công cụ "GetDocument.Insider" khởi động app (không chạy server, không mở DB) chỉ để đọc danh sách
// endpoint rồi ghi backend/openapi.json. Môi trường đó không có user-secrets → đặt chuỗi kết nối GIẢ để
// AddTrendHubPersistence/Hangfire không báo thiếu. App chạy thật KHÔNG đi vào nhánh này.
if (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider")
{
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:Trends"] = "Host=openapi-build-only",
        ["ConnectionStrings:Migrator"] = "Host=openapi-build-only",
    });
}

// Trong môi trường Development, ASP.NET tự đọc user-secrets theo UserSecretsId (trendhub-local).
builder.Services.AddTrendHubPersistence(builder.Configuration);
builder.Services.AddTrendHubIngestion(builder.Configuration);
// Api chỉ là Hangfire CLIENT (đẩy job vào hàng đợi + xem dashboard), KHÔNG chạy job — Worker chạy.
builder.Services.AddTrendHubHangfire(builder.Configuration);
builder.Services.AddOpenApi();   // sinh tài liệu OpenAPI 3.1 từ chính code endpoint

// --- Bước 10: chạy trên server ---
// Khóa API: local Auth:Enabled=false (không cần khóa); server bật bằng biến môi trường Auth__Enabled=true.
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.Section));
builder.Services.AddSingleton<ApiKeyStore>();
// Giới hạn tần suất theo TỪNG khóa (không có khóa → theo IP). Vượt → 429, hệ thống gọi chờ rồi thử lại.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        if (!ctx.Request.Path.StartsWithSegments("/api")) return RateLimitPartition.GetNoLimiter("web");
        var who = ctx.Caller()?.Name ?? "ip:" + ctx.Connection.RemoteIpAddress;
        var perMinute = ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value.RequestsPerMinute;
        return RateLimitPartition.GetFixedWindowLimiter(who, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
        });
    });
});
// Đứng sau proxy (Cloudflare Tunnel) → tin header X-Forwarded-For/Proto để biết IP thật và https.
// Xóa danh sách proxy tin cậy mặc định (chỉ 127.0.0.1) vì proxy nằm ở container khác trong mạng Docker nội bộ.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});
// Mặc định ASP.NET nhận cả số viết dạng chuỗi ("12") → OpenAPI ghi kiểu "number | string" và frontend phải xử lý cả 2.
// Strict: số chỉ là số → type TypeScript sinh ra gọn, đúng (number).
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseStaticFiles();                       // web React đã build nằm trong wwwroot (chỉ có trong bản Docker)
app.UseMiddleware<ApiKeyMiddleware>();      // chặn /api/* và /hangfire khi Auth:Enabled
app.UseRateLimiter();                       // sau ApiKeyMiddleware để biết tên khóa

var auth = app.Services.GetRequiredService<ApiKeyStore>();
if (auth.Enabled && !auth.HasKeys)
    app.Logger.LogWarning("Auth:Enabled=true nhưng chưa có khóa nào (Auth:Keys) → mọi request /api sẽ bị 401.");

app.MapOpenApi();                // GET /openapi/v1.json → frontend sinh type TypeScript từ đây
app.MapScalarApiReference(o => o.WithTitle("TrendHub API"));   // GET /scalar → giao diện thử API

// Dashboard Hangfire: xem job đang chạy / lỗi / lịch, bấm "Trigger now".
// Local: mặc định CHỈ cho truy cập từ chính máy này (localhost).
// Server (Auth bật): ApiKeyMiddleware đã chỉ cho khóa admin đi qua → Hangfire không cần chặn thêm.
app.MapHangfireDashboard("/hangfire", auth.Enabled
    ? new DashboardOptions { DashboardTitle = "TrendHub jobs", Authorization = [new PassThroughDashboardFilter()] }
    : new DashboardOptions { DashboardTitle = "TrendHub jobs" });

// Mỗi file Endpoints/*.cs đăng ký 1 nhóm đường dẫn
app.MapHealthEndpoints();
app.MapCatalogEndpoints();
app.MapSeedEndpoints();
app.MapIngestEndpoints();
app.MapStatsEndpoints();
app.MapVideoEndpoints();
app.MapSoundEndpoints();
app.MapHashtagEndpoints();
app.MapMediaEndpoints();
app.MapAnalysisEndpoints();
app.MapDictionaryEndpoints();
app.MapLlmUsageEndpoints();
app.MapAuthEndpoints();
app.MapExportEndpoints();

// Đường /api/... không tồn tại → 404 JSON (không trả trang web, dễ hiểu hơn cho hệ thống gọi API).
app.Map("/api/{**rest}", () => Results.NotFound(new { error = "Không có endpoint này. Xem /scalar." }))
    .ExcludeFromDescription();
// Mọi đường khác (/videos/123, /sounds…) → index.html để React Router tự hiển thị đúng trang.
if (app.Environment.WebRootPath is { } root && File.Exists(Path.Combine(root, "index.html")))
    app.MapFallbackToFile("index.html");

app.Run();

/// <summary>Cho qua mọi request tới dashboard — việc kiểm tra khóa admin đã làm ở ApiKeyMiddleware.</summary>
sealed class PassThroughDashboardFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context) => true;
}
