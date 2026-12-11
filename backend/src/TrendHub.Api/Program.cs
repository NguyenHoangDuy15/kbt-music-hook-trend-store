using Hangfire;
using Scalar.AspNetCore;
using TrendHub.Api.Endpoints;
using TrendHub.Infrastructure;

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
builder.Services.AddOpenApi();
// Mặc định ASP.NET nhận cả số viết dạng chuỗi ("12") → OpenAPI ghi kiểu "number | string" và frontend phải xử lý cả 2.
// Strict: số chỉ là số → type TypeScript sinh ra gọn, đúng (number).
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict);   // sinh tài liệu OpenAPI 3.1 từ chính code endpoint

var app = builder.Build();

app.MapOpenApi();                // GET /openapi/v1.json → frontend sinh type TypeScript từ đây
app.MapScalarApiReference(o => o.WithTitle("TrendHub API"));   // GET /scalar → giao diện thử API

// Dashboard Hangfire: xem job đang chạy / lỗi / lịch, bấm "Trigger now".
// Mặc định CHỈ cho truy cập từ chính máy này (localhost) → an toàn khi chạy local.
app.MapHangfireDashboard("/hangfire", new DashboardOptions { DashboardTitle = "TrendHub jobs" });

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

app.Run();
