using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrendHub.Domain.Raw;

// Cấu hình EF Core cho schema raw: tên bảng, kiểu cột đặc biệt (jsonb, numeric), khóa ngoại và index.
// Mỗi class IEntityTypeConfiguration<T> ứng với 1 bảng; TrendHubDbContext nạp tất cả bằng ApplyConfigurationsFromAssembly.
// Đổi gì ở đây → phải tạo migration mới (dotnet ef migrations add ...) để DB đổi theo.
namespace TrendHub.Infrastructure.Persistence.Configurations;

internal sealed class IngestRunConfig : IEntityTypeConfiguration<IngestRun>
{
    public void Configure(EntityTypeBuilder<IngestRun> b)
    {
        b.ToTable("ingest_run", Schemas.Raw);
        b.Property(x => x.ParamsJson).HasColumnType("jsonb");   // input đã gửi actor, lưu dạng JSON nhị phân (truy vấn được bằng ->>)
        // BudgetGuard hỏi "tháng này đã tiêu bao nhiêu" → lọc theo started_at
        b.HasIndex(x => x.StartedAt);
        // "lần bấm nút gần nhất của actor X" → tính thời gian chờ 6h giữa 2 lần bấm
        b.HasIndex(x => new { x.Actor, x.Trigger, x.StartedAt });
    }
}

internal sealed class VendorPayloadConfig : IEntityTypeConfiguration<VendorPayload>
{
    public void Configure(EntityTypeBuilder<VendorPayload> b)
    {
        b.ToTable("vendor_payload", Schemas.Raw);
        b.Property(x => x.PayloadJson).HasColumnType("jsonb");
        // Xóa 1 ingest_run → xóa luôn JSON gốc của nó
        b.HasOne(x => x.Run).WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.ObservedAt);   // để sau này dọn payload cũ theo ngày (hiện chưa có job dọn)
    }
}

internal sealed class LlmCallConfig : IEntityTypeConfiguration<LlmCall>
{
    public void Configure(EntityTypeBuilder<LlmCall> b)
    {
        b.ToTable("llm_call", Schemas.Raw);
        b.Property(x => x.CostUsd).HasPrecision(12, 6);   // 1 lần gọi có thể chỉ $0.000123 → cần 6 số lẻ
        b.HasIndex(x => x.At);                           // "tháng này tốn bao nhiêu"
        b.HasIndex(x => new { x.Purpose, x.At });         // "tiền phân loại hook vs tiền viết từ điển"
    }
}
