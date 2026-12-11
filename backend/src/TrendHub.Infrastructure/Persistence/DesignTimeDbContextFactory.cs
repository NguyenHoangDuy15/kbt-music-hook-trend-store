using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace TrendHub.Infrastructure.Persistence;

/// <summary>
/// Chỉ dùng bởi công cụ `dotnet ef` (tạo migration, update DB, đóng gói bundle).
/// Lấy connection "Migrator" (user trendhub_owner — role duy nhất được tạo/sửa bảng)
/// từ user-secrets hoặc biến môi trường ConnectionStrings__Migrator.
/// Khi chạy efbundle, tham số --connection sẽ ghi đè chuỗi này.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<TrendHubDbContext>
{
    public TrendHubDbContext CreateDbContext(string[] args)
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets("trendhub-local")
            .AddEnvironmentVariables()
            .Build();

        // Tạo migration KHÔNG cần kết nối DB thật → cho phép chuỗi giả nếu chưa cấu hình.
        var cs = config.GetConnectionString(DependencyInjection.MigratorConnectionName)
                 ?? "Host=localhost;Database=trendhub;Username=trendhub_owner";

        var options = new DbContextOptionsBuilder<TrendHubDbContext>();
        DependencyInjection.ConfigureDbContext(options, DependencyInjection.BuildDataSource(cs));
        return new TrendHubDbContext(options.Options);
    }
}
