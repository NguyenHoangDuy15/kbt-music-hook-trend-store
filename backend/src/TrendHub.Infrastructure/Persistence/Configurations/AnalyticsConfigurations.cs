using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrendHub.Domain.Analytics;
using TrendHub.Domain.Core;

namespace TrendHub.Infrastructure.Persistence.Configurations;

internal sealed class VideoScoreWeeklyConfig : IEntityTypeConfiguration<VideoScoreWeekly>
{
    public void Configure(EntityTypeBuilder<VideoScoreWeekly> b)
    {
        b.ToTable("video_score_weekly", Schemas.Analytics);
        b.HasKey(x => new { x.Week, x.VideoId });              // 1 video 1 điểm mỗi tuần
        b.HasIndex(x => new { x.Week, x.Rank });                // "top video tuần này"
        b.HasIndex(x => x.VideoId);                             // lịch sử điểm của 1 video
        b.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class WeeklyHotSoundConfig : IEntityTypeConfiguration<WeeklyHotSound>
{
    public void Configure(EntityTypeBuilder<WeeklyHotSound> b)
    {
        b.ToTable("weekly_hot_sound", Schemas.Analytics);
        b.HasKey(x => new { x.Week, x.Rank });
        b.HasIndex(x => new { x.Week, x.MusicId }).IsUnique();  // 1 bài chỉ xuất hiện 1 lần/tuần
    }
}

internal sealed class VideoAnalysisConfig : IEntityTypeConfiguration<VideoAnalysis>
{
    public void Configure(EntityTypeBuilder<VideoAnalysis> b)
    {
        b.ToTable("video_analysis", Schemas.Analytics);
        b.Property(x => x.RawJson).HasColumnType("jsonb");
        b.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
        // Cùng video + cùng độ sâu + cùng phiên bản prompt → chỉ 1 kết quả (chạy lại không nhân đôi)
        b.HasIndex(x => new { x.VideoId, x.Depth, x.PromptVersion }).IsUnique();
        b.HasIndex(x => x.HookTypePrimary);
        b.HasIndex(x => x.Format);
    }
}

internal sealed class VideoMediaFeatureConfig : IEntityTypeConfiguration<VideoMediaFeature>
{
    public void Configure(EntityTypeBuilder<VideoMediaFeature> b)
    {
        b.ToTable("video_media_feature", Schemas.Analytics);
        b.HasKey(x => x.VideoId);                               // 1 video 1 dòng (chạy lại = ghi đè)
        b.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.Pacing);
    }
}

internal sealed class VideoLabelConfig : IEntityTypeConfiguration<VideoLabel>
{
    public void Configure(EntityTypeBuilder<VideoLabel> b)
    {
        b.ToTable("video_label", Schemas.Analytics);
        b.HasKey(x => x.VideoId);
        b.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class HookEmbeddingConfig : IEntityTypeConfiguration<HookEmbedding>
{
    public void Configure(EntityTypeBuilder<HookEmbedding> b)
    {
        b.ToTable("hook_embedding", Schemas.Analytics);
        b.HasKey(x => new { x.VideoId, x.Model });
        b.Property(x => x.Embedding).HasColumnType("vector(384)");   // bge-small: 384 chiều
        b.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
        // HNSW + cosine: tìm "10 hook giống nhất" nhanh kể cả khi có hàng trăm nghìn vector
        b.HasIndex(x => x.Embedding).HasMethod("hnsw").HasOperators("vector_cosine_ops");
    }
}

internal sealed class HookClusterConfig : IEntityTypeConfiguration<HookCluster>
{
    public void Configure(EntityTypeBuilder<HookCluster> b)
    {
        b.ToTable("hook_cluster", Schemas.Analytics);
        b.HasMany(x => x.Members).WithOne().HasForeignKey(m => m.ClusterId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.Week);
    }
}

internal sealed class HookClusterMemberConfig : IEntityTypeConfiguration<HookClusterMember>
{
    public void Configure(EntityTypeBuilder<HookClusterMember> b)
    {
        b.ToTable("hook_cluster_member", Schemas.Analytics);
        b.HasKey(x => new { x.ClusterId, x.VideoId });
    }
}

internal sealed class StyleDictionaryEntryConfig : IEntityTypeConfiguration<StyleDictionaryEntry>
{
    public void Configure(EntityTypeBuilder<StyleDictionaryEntry> b)
    {
        b.ToTable("style_dictionary_entry", Schemas.Analytics);
        b.HasIndex(x => x.Slug).IsUnique();
        b.HasIndex(x => x.Kind);
    }
}
