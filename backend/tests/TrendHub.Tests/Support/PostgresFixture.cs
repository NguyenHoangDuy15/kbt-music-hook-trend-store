using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using TrendHub.Infrastructure;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Tests.Support;

/// <summary>
/// 1 container Postgres (cùng image với docker-compose) dùng chung cho mọi test trong collection "db".
/// Mỗi test gọi ResetAsync() để có dữ liệu sạch mà không phải bật container mới (nhanh hơn nhiều).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();

    private Npgsql.NpgsqlDataSource? _dataSource;

    public string ConnectionString => _pg.GetConnectionString();

    /// <summary>1 pool kết nối cho mọi test (mỗi test tạo pool riêng → vượt max_connections = 100).</summary>
    public Npgsql.NpgsqlDataSource DataSource => _dataSource ??= DependencyInjection.BuildDataSource(ConnectionString);

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        await using var db = NewContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null) await _dataSource.DisposeAsync();
        await _pg.DisposeAsync();
    }

    public TrendHubDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<TrendHubDbContext>();
        DependencyInjection.ConfigureDbContext(options, DataSource);
        return new TrendHubDbContext(options.Options);
    }

    /// <summary>Xóa sạch dữ liệu mọi bảng của 3 schema (giữ cấu trúc).</summary>
    public async Task ResetAsync()
    {
        await using var db = NewContext();
        await db.Database.ExecuteSqlRawAsync("""
            do $$ declare r record; begin
              for r in select schemaname, tablename from pg_tables where schemaname in ('raw','core','analytics') loop
                execute format('truncate table %I.%I restart identity cascade', r.schemaname, r.tablename);
              end loop; end $$;
            """);
    }
}

[CollectionDefinition("db")]
public sealed class DbCollection : ICollectionFixture<PostgresFixture>;
