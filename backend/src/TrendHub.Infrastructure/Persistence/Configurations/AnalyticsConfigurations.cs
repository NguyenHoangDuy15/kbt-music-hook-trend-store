using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrendHub.Domain.Analytics;
using TrendHub.Domain.Core;

// Cấu hình EF Core cho schema analytics (dữ liệu SUY RA: điểm, nhạc hot, kết quả AI, từ điển, cụm hook).
// Phần lớn bảng ở đây xóa đi tính lại được; khóa ghép (week, ...) giúp "xóa của tuần rồi ghi lại" mà không nhân đôi.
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
        b.HasKey(x => new { x.Week, x.Rank });                  // mỗi tuần hạng 1..150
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
        b.HasIndex(x => x.HookTypePrimary);   // lọc video theo kiểu hook trên web
        b.HasIndex(x => x.Format);            // lọc theo format
    }
}

internal sealed class VideoMediaFeatureConfig : IEntityTypeConfiguration<VideoMediaFeature>
{
    public void Configure(EntityTypeBuilder<VideoMediaFeature> b)
    {
        b.ToTable("video_media_feature", Schemas.Analytics);
        b.HasKey(x => x.VideoId);                               // 1 video 1 dòng (chạy lại = ghi đè)
        b.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.Pacing);                              // lọc video theo nhịp cắt cảnh
    }
}

internal sealed class VideoLabelConfig : IEntityTypeConfiguration<VideoLabel>
{
    public void Configure(EntityTypeBuilder<VideoLabel> b)
    {
        b.ToTable("video_label", Schemas.Analytics);
        b.HasKey(x => x.VideoId);   // nhãn người gắn: 1 video 1 nhãn (gắn lại = sửa)
        b.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class HookEmbeddingConfig : IEntityTypeConfiguration<HookEmbedding>
{
    public void Configure(EntityTypeBuilder<HookEmbedding> b)
    {
        b.ToTable("hook_embedding", Schemas.Analytics);
        b.HasKey(x => new { x.VideoId, x.Model });   // đổi model nhúng → vector mới nằm cạnh vector cũ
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
        // Xóa cụm của tuần (khi dựng lại) → thành viên tự xóa theo
        b.HasMany(x => x.Members).WithOne().HasForeignKey(m => m.ClusterId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.Week);
    }
}

internal sealed class HookClusterMemberConfig : IEntityTypeConfiguration<HookClusterMember>
{
    public void Configure(EntityTypeBuilder<HookClusterMember> b)
    {
        b.ToTable("hook_cluster_member", Schemas.Analytics);
        b.HasKey(x => new { x.ClusterId, x.VideoId });   // VideoId là tham chiếu mềm (không FK) tới core.video
    }
}

internal sealed class StyleDictionaryEntryConfig : IEntityTypeConfiguration<StyleDictionaryEntry>
{
    public void Configure(EntityTypeBuilder<StyleDictionaryEntry> b)
    {
        b.ToTable("style_dictionary_entry", Schemas.Analytics);
        b.HasIndex(x => x.Slug).IsUnique();   // slug ổn định giữa các tuần (vd hook-pov) → upsert theo slug
        b.HasIndex(x => x.Kind);              // tab Hook / Format / Pacing
    }
}
