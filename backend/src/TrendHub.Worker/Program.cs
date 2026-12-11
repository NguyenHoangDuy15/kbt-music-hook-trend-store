using TrendHub.Infrastructure;
using TrendHub.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddTrendHubPersistence(builder.Configuration);
// Bước 3 sẽ thêm Hangfire (lập lịch job hằng tuần + hàng đợi cho nút bấm) tại đây.
builder.Services.AddHostedService<StartupCheck>();

builder.Build().Run();
