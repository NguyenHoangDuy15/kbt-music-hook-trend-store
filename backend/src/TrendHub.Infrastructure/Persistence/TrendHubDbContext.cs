using Microsoft.EntityFrameworkCore;
using TrendHub.Domain.Analytics;
using TrendHub.Domain.Core;
using TrendHub.Domain.Raw;

namespace TrendHub.Infrastructure.Persistence;

/// <summary>
/// "Cửa ngõ" EF Core vào Postgres. Mỗi DbSet = 1 bảng.
/// Cấu hình chi tiết từng bảng nằm trong thư mục Configurations/ (Fluent API)
/// để entity trong Domain sạch, không dính attribute của EF.
/// </summary>
public class TrendHubDbContext(DbContextOptions<TrendHubDbContext> options) : DbContext(options)
{
    // raw
    public DbSet<IngestRun> IngestRuns => Set<IngestRun>();
    public DbSet<VendorPayload> VendorPayloads => Set<VendorPayload>();
    public DbSet<LlmCall> LlmCalls => Set<LlmCall>();
    // core
    public DbSet<Seed> Seeds => Set<Seed>();
    public DbSet<Author> Authors => Set<Author>();
    public DbSet<Sound> Sounds => Set<Sound>();
    public DbSet<SoundChartEntry> SoundChartEntries => Set<SoundChartEntry>();
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<VideoHashtag> VideoHashtags => Set<VideoHashtag>();
    public DbSet<VideoSource> VideoSources => Set<VideoSource>();
    public DbSet<VideoSnapshot> VideoSnapshots => Set<VideoSnapshot>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    // analytics
    public DbSet<VideoScoreWeekly> VideoScores => Set<VideoScoreWeekly>();
    public DbSet<WeeklyHotSound> WeeklyHotSounds => Set<WeeklyHotSound>();
    public DbSet<VideoAnalysis> VideoAnalyses => Set<VideoAnalysis>();
    public DbSet<VideoMediaFeature> VideoMediaFeatures => Set<VideoMediaFeature>();
    public DbSet<VideoLabel> VideoLabels => Set<VideoLabel>();
    public DbSet<HookEmbedding> HookEmbeddings => Set<HookEmbedding>();
    public DbSet<HookCluster> HookClusters => Set<HookCluster>();
    public DbSet<HookClusterMember> HookClusterMembers => Set<HookClusterMember>();
    public DbSet<StyleDictionaryEntry> StyleDictionaryEntries => Set<StyleDictionaryEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Extension cần có. Trên DB local/test: migration tự tạo.
        // Trên server managed: admin đã tạo sẵn bằng db/sql/roles.sql → lệnh "IF NOT EXISTS" bỏ qua.
        modelBuilder.HasPostgresExtension("vector");
        modelBuilder.HasPostgresExtension("pg_trgm");

        // Nạp mọi class IEntityTypeConfiguration<T> trong assembly này.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TrendHubDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Mọi enum lưu dạng chuỗi ("Weekly", "Top50") thay vì số (0, 1).
        configurationBuilder.Properties<Enum>().HaveConversion<string>();
        // Mọi decimal (tiền USD) lưu numeric(12,6): đủ chính xác cho $0.000180/video.
        configurationBuilder.Properties<decimal>().HavePrecision(12, 6);
    }
}
