using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrendHub.Domain.Raw;

namespace TrendHub.Infrastructure.Persistence.Configurations;

internal sealed class IngestRunConfig : IEntityTypeConfiguration<IngestRun>
{
    public void Configure(EntityTypeBuilder<IngestRun> b)
    {
        b.ToTable("ingest_run", Schemas.Raw);
        b.Property(x => x.ParamsJson).HasColumnType("jsonb");
        // BudgetGuard hỏi "tháng này đã tiêu bao nhiêu" → lọc theo started_at
        b.HasIndex(x => x.StartedAt);
        b.HasIndex(x => new { x.Actor, x.Trigger, x.StartedAt });
    }
}

internal sealed class VendorPayloadConfig : IEntityTypeConfiguration<VendorPayload>
{
    public void Configure(EntityTypeBuilder<VendorPayload> b)
    {
        b.ToTable("vendor_payload", Schemas.Raw);
        b.Property(x => x.PayloadJson).HasColumnType("jsonb");
        b.HasOne(x => x.Run).WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.ObservedAt);   // RetentionJob xóa payload > 90 ngày
    }
}

internal sealed class LlmCallConfig : IEntityTypeConfiguration<LlmCall>
{
    public void Configure(EntityTypeBuilder<LlmCall> b)
    {
        b.ToTable("llm_call", Schemas.Raw);
        b.Property(x => x.CostUsd).HasPrecision(12, 6);
        b.HasIndex(x => x.At);                           // "tháng này tốn bao nhiêu"
        b.HasIndex(x => new { x.Purpose, x.At });
    }
}
