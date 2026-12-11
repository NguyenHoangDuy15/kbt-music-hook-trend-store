using Hangfire;
using Scalar.AspNetCore;
using TrendHub.Api.Endpoints;
using TrendHub.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Trong môi trường Development, ASP.NET tự đọc user-secrets theo UserSecretsId (trendhub-local).
builder.Services.AddTrendHubPersistence(builder.Configuration);
builder.Services.AddTrendHubIngestion(builder.Configuration);
// Api chỉ là Hangfire CLIENT (đẩy job vào hàng đợi + xem dashboard), KHÔNG chạy job — Worker chạy.
builder.Services.AddTrendHubHangfire(builder.Configuration);
builder.Services.AddOpenApi();   // sinh tài liệu OpenAPI 3.1 từ chính code endpoint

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

app.Run();
