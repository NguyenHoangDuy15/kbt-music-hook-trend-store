using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrendHub.Domain.Core;

// Cấu hình EF Core cho schema core (dữ liệu đã chuẩn hóa): khóa chính tự nhiên của TikTok (video_id, music_id),
// unique index chống trùng, index trigram để tìm mờ, và khóa ngoại cascade cho bảng con của video.
// Quy ước: chỉ bảng CON thật sự (hashtag, snapshot, source, media) mới có FK; quan hệ tới sound/author/seed là
// "tham chiếu mềm" vì dữ liệu đến từ nhiều nguồn và có thể đến trước bảng cha.
namespace TrendHub.Infrastructure.Persistence.Configurations;

internal sealed class SeedConfig : IEntityTypeConfiguration<Seed>
{
    public void Configure(EntityTypeBuilder<Seed> b)
    {
        b.ToTable("seed", Schemas.Core);
        b.HasIndex(x => new { x.Kind, x.Value }).IsUnique();   // 1 hashtag chỉ là 1 seed
    }
}

internal sealed class AuthorConfig : IEntityTypeConfiguration<Author>
{
    public void Configure(EntityTypeBuilder<Author> b)
    {
        b.ToTable("author", Schemas.Core);
        b.HasIndex(x => x.UniqueId);   // tìm creator theo @handle
    }
}

internal sealed class SoundConfig : IEntityTypeConfiguration<Sound>
{
    public void Configure(EntityTypeBuilder<Sound> b)
    {
        b.ToTable("sound", Schemas.Core);
        b.HasKey(x => x.MusicId);   // khóa = id của TikTok → thấy lại bài cũ thì cập nhật, không thêm dòng
        // Index trigram: tìm gần đúng tên bài ("espresso" khớp "Espresso (sped up)")
        b.HasIndex(x => x.Title).HasMethod("gin").HasOperators("gin_trgm_ops");
    }
}

internal sealed class SoundChartEntryConfig : IEntityTypeConfiguration<SoundChartEntry>
{
    public void Configure(EntityTypeBuilder<SoundChartEntry> b)
    {
        b.ToTable("sound_chart_entry", Schemas.Core);
        // Dòng chart luôn đi sau khi đã upsert bài nhạc → đặt FK thật được
        b.HasOne(x => x.Sound).WithMany().HasForeignKey(x => x.MusicId);
        b.HasIndex(x => new { x.Chart, x.ObservedAt });       // "chart Viral50 ngày X"
        b.HasIndex(x => new { x.MusicId, x.ObservedAt });     // "lịch sử hạng của bài Y"
    }
}

internal sealed class VideoConfig : IEntityTypeConfiguration<Video>
{
    public void Configure(EntityTypeBuilder<Video> b)
    {
        b.ToTable("video", Schemas.Core);
        b.HasKey(x => x.VideoId);
        // MusicId, AuthorId: CHỦ Ý không đặt khóa ngoại (tham chiếu mềm) — xem docs/guide/02.
        b.HasIndex(x => x.MusicId);
        b.HasIndex(x => x.AuthorId);
        b.HasIndex(x => x.FirstSeenAt);       // "video mới thấy tuần này"
        b.HasIndex(x => x.CreatedAtTiktok);   // lọc theo ngày đăng, heatmap giờ đăng
        b.HasIndex(x => x.Caption).HasMethod("gin").HasOperators("gin_trgm_ops");   // tìm mờ trong caption

        // Bảng con: xóa video → xóa hashtag + snapshot của nó
        b.HasMany(x => x.Hashtags).WithOne().HasForeignKey(h => h.VideoId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Snapshots).WithOne().HasForeignKey(s => s.VideoId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class VideoHashtagConfig : IEntityTypeConfiguration<VideoHashtag>
{
    public void Configure(EntityTypeBuilder<VideoHashtag> b)
    {
        b.ToTable("video_hashtag", Schemas.Core);
        b.HasKey(x => new { x.VideoId, x.Tag });
        b.HasIndex(x => x.Tag);                                // "top hashtag tuần này"
    }
}

internal sealed class VideoSourceConfig : IEntityTypeConfiguration<VideoSource>
{
    public void Configure(EntityTypeBuilder<VideoSource> b)
    {
        b.ToTable("video_source", Schemas.Core);
        b.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Domain.Raw.IngestRun>().WithMany().HasForeignKey(x => x.RunId);
        b.HasIndex(x => new { x.VideoId, x.RunId }).IsUnique();   // trong 1 run chỉ ghi 1 lần
        b.HasIndex(x => x.SeedId);   // "seed X đã tìm ra bao nhiêu video tốt"
    }
}

internal sealed class VideoSnapshotConfig : IEntityTypeConfiguration<VideoSnapshot>
{
    public void Configure(EntityTypeBuilder<VideoSnapshot> b)
    {
        b.ToTable("video_snapshot", Schemas.Core);
        b.HasIndex(x => new { x.VideoId, x.ObservedAt });   // snapshot mới nhất / cũ hơn 12h của 1 video (tính velocity)
    }
}

internal sealed class MediaAssetConfig : IEntityTypeConfiguration<MediaAsset>
{
    public void Configure(EntityTypeBuilder<MediaAsset> b)
    {
        b.ToTable("media_asset", Schemas.Core);
        b.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.VideoId, x.Kind });   // "video này đã có MP4 chưa"
        b.HasIndex(x => x.StorageKey).IsUnique();     // 1 file trong S3 chỉ được ghi sổ 1 lần
        b.HasIndex(x => x.DeleteAfter);               // RetentionJob tìm file hết hạn
    }
}
