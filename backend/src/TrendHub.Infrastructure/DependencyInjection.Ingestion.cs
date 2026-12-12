using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using TrendHub.Application.Budget;
using TrendHub.Application.Ingestion;
using TrendHub.Infrastructure.Analytics;
using TrendHub.Infrastructure.Apify;
using TrendHub.Infrastructure.Apify.Hashtags;
using TrendHub.Infrastructure.Apify.Sounds;
using TrendHub.Infrastructure.Apify.Videos;
using TrendHub.Infrastructure.Budget;
using TrendHub.Infrastructure.Ingestion;
using TrendHub.Infrastructure.Jobs;
using TrendHub.Infrastructure.Media;
using TrendHub.Application.Media;
using TrendHub.Application.Analysis;
using TrendHub.Infrastructure.Analysis;
using TrendHub.Application.Dictionary;
using TrendHub.Infrastructure.Dictionary;

// "Bảng nối dây" của toàn hệ thống: đăng ký mọi Options, HttpClient, nguồn dữ liệu (Apify), service, job, phích cắm AI.
// Api và Worker đều gọi AddTrendHubIngestion → cùng 1 cách dựng service; khác nhau chỉ ở chỗ Worker có thêm Hangfire server.
// Vòng đời: Scoped = mỗi job/request 1 bản (đi cùng DbContext); Singleton = dùng chung cả app (S3 client, Whisper, Claude client).
namespace TrendHub.Infrastructure;

public static class DependencyInjectionIngestion
{
    /// <summary>Apify client, nguồn dữ liệu, BudgetGuard, dịch vụ nạp và các job.</summary>
    public static IServiceCollection AddTrendHubIngestion(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(TimeProvider.System);   // "đồng hồ" tiêm vào được → test giả lập thời gian
        services.Configure<ApifyOptions>(config.GetSection(ApifyOptions.Section));
        services.Configure<ApifyBudgetOptions>(config.GetSection("Budget:Apify"));

        services.AddHttpClient<ApifyClient>((sp, http) =>
            {
                var o = config.GetSection(ApifyOptions.Section).Get<ApifyOptions>() ?? new ApifyOptions();
                http.BaseAddress = new Uri(o.BaseUrl);
            })
            .AddStandardResilienceHandler(r =>
            {
                // Long-poll waitForFinish=60s → mỗi lần gọi cần > 60s (mặc định chỉ 10s)
                r.AttemptTimeout.Timeout = TimeSpan.FromSeconds(90);
                r.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(5);
                r.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(3);   // phải ≥ 2 × AttemptTimeout
                // KHÔNG retry POST/PUT/DELETE: POST "bắt đầu run" mà retry = chạy actor 2 lần = trả tiền 2 lần
                r.Retry.DisableForUnsafeHttpMethods();
            });

        // Bước 3–4: nguồn Apify (phích cắm cho ISoundChartSource / IVideoSource / ISeedSource) + dịch vụ nạp + job
        services.AddScoped<ISoundChartSource, KhadinakbarSoundSource>();
        services.AddScoped<IBudgetGuard, BudgetGuard>();
        services.AddScoped<SoundChartIngestionService>();
        services.AddScoped<SoundChartJob>();
        services.AddScoped<IVideoSource, NextgensdaVideoSource>();
        services.AddScoped<VideoCollectPlanner>();
        services.AddScoped<VideoIngestionService>();
        services.AddScoped<VideoCollectJob>();
        services.AddScoped<ISeedSource, KhadinakbarHashtagSource>();
        services.AddScoped<HashtagTrendIngestionService>();
        services.AddScoped<HashtagTrendJob>();
        // Bước 5: điểm, nhạc hot, snowball (chỉ đọc/ghi DB)
        services.Configure<AnalyticsOptions>(config.GetSection(AnalyticsOptions.Section));
        services.AddScoped<VideoScoreService>();
        services.AddScoped<HotSoundService>();
        services.AddScoped<SnowballSeedService>();
        services.AddScoped<ScoreJob>();
        services.AddScoped<WeeklyHotSoundJob>();
        services.AddScoped<SeedRefreshJob>();
        services.AddScoped<WeeklyPipelineJob>();
        // Bước 6: kho S3 + chép ảnh bìa
        services.Configure<S3Options>(config.GetSection(S3Options.Section));
        services.Configure<CoverCopyOptions>(config.GetSection(CoverCopyOptions.Section));
        services.AddSingleton<IMediaStore, S3MediaStore>();   // 1 S3 client cho cả app (giữ kết nối)
        services.AddHttpClient(CoverCopyService.HttpClientName, h =>
            {
                h.Timeout = TimeSpan.FromSeconds(20);
                h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; TrendHub/1.0)");
            });
        services.AddScoped<CoverCopyService>();
        services.AddScoped<CoverCopyJob>();
        // Bước 7: tải MP4 → ffmpeg + Whisper (miễn phí) → "ổ cắm" AI phân loại hook
        services.Configure<AnalysisOptions>(config.GetSection(AnalysisOptions.Section));
        services.AddHttpClient(MediaDownloadService.HttpClientName, h =>
            {
                h.Timeout = TimeSpan.FromSeconds(60);
                h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; TrendHub/1.0)");
            });
        services.AddScoped<MediaDownloadService>();
        services.AddSingleton<IMediaExtractor, FfmpegExtractor>();
        services.AddSingleton<ITranscriber, WhisperTranscriber>();   // giữ model Whisper đã nạp cho cả app
        services.AddScoped<MediaPrepareService>();
        // Sổ chi phí AI + lớp gọi Claude dùng chung (phân loại hook, viết từ điển). Không có key → IsReady = false, không gọi.
        services.Configure<ClaudeOptions>(config.GetSection(ClaudeOptions.Section));
        services.AddSingleton<ILlmUsageLog, LlmUsageLog>();   // singleton nhưng tự mở scope DB riêng mỗi lần ghi
        services.AddSingleton<ClaudeJsonCaller>();
        services.AddHookAnalyzer(config);
        services.AddScoped<HookAnalyzeService>();
        services.AddScoped<RetentionService>();
        services.AddScoped<MediaDownloadJob>();
        services.AddScoped<MediaPrepareJob>();
        services.AddScoped<HookAnalyzeJob>();
        services.AddScoped<RetentionJob>();
        // Bước 8: từ điển style (Python gom cụm miễn phí + AI viết chữ)
        services.Configure<DictionaryOptions>(config.GetSection(DictionaryOptions.Section));
        services.AddSingleton<IHookClusterer, PythonHookClusterer>();
        services.AddDictionaryWriter(config);
        services.AddScoped<DictionaryBuildService>();
        services.AddScoped<DictionaryJob>();
        return services;
    }

    /// <summary>
    /// Chọn "phích cắm" AI theo Analysis:Analyzer. Thêm AI mới = thêm 1 class IHookAnalyzer + 1 dòng case ở đây.
    /// </summary>
    private static void AddHookAnalyzer(this IServiceCollection services, IConfiguration config)
    {
        var name = (config[$"{AnalysisOptions.Section}:Analyzer"] ?? "none").Trim().ToLowerInvariant();
        switch (name)
        {
            case "none":
                services.AddSingleton<IHookAnalyzer, NoHookAnalyzer>();
                break;
            case "claude":
                // Thiếu key không làm sập app: IsReady = false → job bỏ qua, web báo "thiếu key".
                services.AddSingleton<IHookAnalyzer, ClaudeHookAnalyzer>();
                break;
            default:
                throw new InvalidOperationException(
                    $"Analysis:Analyzer = \"{name}\" chưa có phích cắm. Giá trị hợp lệ hiện tại: \"none\", \"claude\".");
        }
    }

    /// <summary>Chọn AI viết từ điển theo Dictionary:Writer ("none" | "claude").</summary>
    private static void AddDictionaryWriter(this IServiceCollection services, IConfiguration config)
    {
        var name = (config[$"{DictionaryOptions.Section}:Writer"] ?? "none").Trim().ToLowerInvariant();
        switch (name)
        {
            case "none":
                services.AddSingleton<IDictionaryWriter, NoDictionaryWriter>();
                break;
            case "claude":
                services.AddSingleton<IDictionaryWriter, ClaudeDictionaryWriter>();
                break;
            default:
                throw new InvalidOperationException(
                    $"Dictionary:Writer = \"{name}\" chưa có phích cắm. Giá trị hợp lệ: \"none\", \"claude\".");
        }
    }

    /// <summary>
    /// Hangfire lưu hàng đợi/lịch/lịch sử job trong chính Postgres (schema "hangfire").
    /// Dùng connection Migrator (trendhub_owner) vì Hangfire tự tạo bảng của nó lúc khởi động.
    /// Api gọi hàm này để có client (enqueue) + dashboard; Worker gọi thêm AddHangfireServer để CHẠY job.
    /// </summary>
    public static IServiceCollection AddTrendHubHangfire(this IServiceCollection services, IConfiguration config)
    {
        var cs = config.GetConnectionString(DependencyInjection.MigratorConnectionName)
                 ?? throw new InvalidOperationException("Thiếu ConnectionStrings:Migrator (Hangfire cần). Chạy scripts/dev-secrets.sh");

        services.AddHangfire(h => h
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(cs), new PostgreSqlStorageOptions
            {
                SchemaName = "hangfire",
                PrepareSchemaIfNecessary = true,
                QueuePollInterval = TimeSpan.FromSeconds(5),   // job mới được nhặt trong ≤ 5s
            }));
        return services;
    }
}
