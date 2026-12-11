using TrendHub.Domain;

namespace TrendHub.Application.Budget;

/// <summary>Mỗi lần gọi Apify thuộc 1 "ngăn" ngân sách.</summary>
public enum BudgetBucket
{
    WeeklySounds,    // job hằng tuần lấy chart nhạc
    WeeklyVideos,    // job hằng tuần lấy video
    ManualSounds,    // nút "Lấy thêm nhạc hot mới"
    ManualVideos,    // nút "Lấy thêm video"
    Pilot,           // tuần chạy thử
    WeeklySeeds,     // job hằng tuần lấy hashtag trend (Creative Center) làm seed tìm video
}

/// <summary>Cấu hình ngân sách (appsettings.json → "Budget:Apify").</summary>
public sealed class ApifyBudgetOptions
{
    /// <summary>Trần tổng/tháng. Để thấp hơn $5 một chút làm dự phòng.</summary>
    public decimal MonthlyUsd { get; set; } = 4.6m;
    /// <summary>Trần riêng cho nút bấm nhạc/tháng.</summary>
    public decimal ManualSoundsMonthlyUsd { get; set; } = 0.5m;
    /// <summary>Trần riêng cho nút bấm video/tháng.</summary>
    public decimal ManualVideosMonthlyUsd { get; set; } = 0.25m;
    /// <summary>Khoảng chờ tối thiểu giữa 2 lần bấm nút nhạc (chart được cache ~6h).</summary>
    public double SoundRefreshCooldownHours { get; set; } = 6;
}

/// <summary>Số liệu chi tiêu hiện tại (BudgetGuard đọc từ DB + Apify rồi đưa vào).</summary>
public sealed record SpendSnapshot(
    decimal MonthSpentUsd,
    decimal BucketSpentUsd,
    DateTimeOffset? LastRunOfBucketAt);

public sealed record BudgetDecision(bool Allowed, string? Reason, DateTimeOffset? NextAllowedAt = null)
{
    public static BudgetDecision Ok() => new(true, null);
    public static BudgetDecision Deny(string reason, DateTimeOffset? next = null) => new(false, reason, next);
}

/// <summary>
/// Luật ngân sách — HÀM THUẦN: cùng đầu vào → cùng kết quả, không gọi DB/HTTP.
/// Nhờ vậy test được mọi tình huống trong vài mili-giây (xem BudgetPolicyTests).
/// </summary>
public static class BudgetPolicy
{
    public static BudgetBucket BucketFor(IngestTrigger trigger, bool isSound) => trigger switch
    {
        IngestTrigger.Manual => isSound ? BudgetBucket.ManualSounds : BudgetBucket.ManualVideos,
        IngestTrigger.Pilot => BudgetBucket.Pilot,
        _ => isSound ? BudgetBucket.WeeklySounds : BudgetBucket.WeeklyVideos,
    };

    public static BudgetDecision Decide(
        BudgetBucket bucket, decimal estimateUsd, SpendSnapshot spend, ApifyBudgetOptions o, DateTimeOffset now)
    {
        // Luật 1: tổng tháng không vượt trần (áp cho MỌI ngăn)
        if (spend.MonthSpentUsd + estimateUsd > o.MonthlyUsd)
            return BudgetDecision.Deny(
                $"Vượt trần tháng: đã dùng ${spend.MonthSpentUsd:0.00} + ước tính ${estimateUsd:0.00} > ${o.MonthlyUsd:0.00}");

        // Luật 2: nút bấm có trần riêng → bấm nhiều cũng không ăn vào tiền của job hằng tuần
        var bucketCap = bucket switch
        {
            BudgetBucket.ManualSounds => o.ManualSoundsMonthlyUsd,
            BudgetBucket.ManualVideos => o.ManualVideosMonthlyUsd,
            _ => (decimal?)null,
        };
        if (bucketCap is { } cap && spend.BucketSpentUsd + estimateUsd > cap)
            return BudgetDecision.Deny(
                $"Vượt trần nút bấm tháng này: ${spend.BucketSpentUsd:0.00} + ${estimateUsd:0.00} > ${cap:0.00}");

        // Luật 3: nút nhạc có thời gian chờ (chart cache ~6h → bấm sớm hơn không ra bài mới, chỉ tốn tiền)
        if (bucket == BudgetBucket.ManualSounds && spend.LastRunOfBucketAt is { } last)
        {
            var next = last.AddHours(o.SoundRefreshCooldownHours);
            if (now < next)
                return BudgetDecision.Deny($"Đang trong thời gian chờ, bấm lại sau {next:yyyy-MM-dd HH:mm} UTC", next);
        }

        return BudgetDecision.Ok();
    }
}

/// <summary>Cổng kiểm tra ngân sách — Infrastructure hiện thực (đọc chi tiêu từ DB + Apify).</summary>
public interface IBudgetGuard
{
    Task<BudgetDecision> CheckAsync(BudgetBucket bucket, string actor, decimal estimateUsd, CancellationToken ct);
}
