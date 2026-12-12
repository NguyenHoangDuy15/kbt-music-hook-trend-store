using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TrendHub.Infrastructure.Persistence;

// Đăng ký kết nối Postgres + EF Core. 2 connection string, 2 user DB khác quyền:
//   Trends   (trendhub_app)   → Api/Worker đọc/ghi dữ liệu, KHÔNG sửa được cấu trúc bảng.
//   Migrator (trendhub_owner) → migration (dotnet ef / efbundle) và Hangfire (tự tạo bảng schema hangfire).
namespace TrendHub.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Tên connection string ứng dụng dùng (user trendhub_app).</summary>
    public const string AppConnectionName = "Trends";
    /// <summary>Tên connection string cho migration + Hangfire (user trendhub_owner).</summary>
    public const string MigratorConnectionName = "Migrator";

    /// <summary>
    /// Đăng ký Postgres cho Api/Worker. ĐIỂM DUY NHẤT biết connection string đến từ đâu:
    ///   - local : user-secrets  (ConnectionStrings:Trends)
    ///   - server: biến môi trường ConnectionStrings__Trends
    /// → đổi sang DB server = đổi chuỗi này, không sửa code.
    /// </summary>
    public static IServiceCollection AddTrendHubPersistence(this IServiceCollection services, IConfiguration config)
    {
        var connectionString = config.GetConnectionString(AppConnectionName)
            ?? throw new InvalidOperationException(
                $"Thiếu ConnectionStrings:{AppConnectionName}. Chạy scripts/dev-secrets.sh (local) " +
                $"hoặc đặt biến môi trường ConnectionStrings__{AppConnectionName} (server).");

        // NpgsqlDataSource: quản lý pool kết nối + đăng ký kiểu 'vector' của pgvector.
        // Dùng chung cho EF Core VÀ cho truy vấn SQL thô / COPY hàng loạt (Bước 4).
        var dataSource = BuildDataSource(connectionString);
        services.AddSingleton(dataSource);

        services.AddDbContext<TrendHubDbContext>(o => ConfigureDbContext(o, dataSource));
        return services;
    }

    /// <summary>Tạo pool kết nối có hiểu kiểu vector (pgvector). Test cũng gọi hàm này để dùng chung 1 pool.</summary>
    public static NpgsqlDataSource BuildDataSource(string connectionString)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        builder.UseVector();
        return builder.Build();
    }

    /// <summary>Cấu hình EF Core dùng chung cho app, test và DesignTimeDbContextFactory.</summary>
    public static void ConfigureDbContext(DbContextOptionsBuilder o, NpgsqlDataSource dataSource) =>
        o.UseNpgsql(dataSource, npgsql =>
            {
                npgsql.UseVector();
                // Bảng lịch sử migration đặt tên snake_case cho đồng bộ
                npgsql.MigrationsHistoryTable("__ef_migrations_history", "public");
            })
         // VideoId → video_id, IngestRun → ingest_run ... (chuẩn đặt tên Postgres)
         .UseSnakeCaseNamingConvention();
}
