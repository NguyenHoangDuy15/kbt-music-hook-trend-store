using Hangfire;
using TrendHub.Infrastructure;
using TrendHub.Infrastructure.Jobs;
using TrendHub.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddTrendHubPersistence(builder.Configuration);
builder.Services.AddTrendHubIngestion(builder.Configuration);
builder.Services.AddTrendHubHangfire(builder.Configuration);

// Worker = nơi CHẠY job. WorkerCount nhỏ: job của ta gọi API bên ngoài, không cần chạy song song nhiều.
builder.Services.AddHangfireServer(o =>
{
    o.ServerName = $"trendhub-worker-{Environment.MachineName}";
    o.WorkerCount = 2;
});

builder.Services.AddHostedService<StartupCheck>();

var host = builder.Build();

// Đăng ký (hoặc cập nhật) lịch hằng tuần. Gọi lại mỗi lần khởi động là an toàn (AddOrUpdate).
var recurring = host.Services.GetRequiredService<IRecurringJobManager>();
recurring.AddOrUpdate<WeeklyPipelineJob>(
    WeeklyPipelineJob.RecurringId,
    j => j.Run(),
    WeeklyPipelineJob.Cron,
    new RecurringJobOptions { TimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York") });

// Bước 7: dọn MP4/khung hình hết hạn mỗi ngày
recurring.AddOrUpdate<RetentionJob>(
    RetentionJob.RecurringId,
    j => j.RunAsync(CancellationToken.None),
    RetentionJob.Cron,
    new RecurringJobOptions { TimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York") });

host.Run();
