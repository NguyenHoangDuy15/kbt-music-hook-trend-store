using TrendHub.Application.Budget;
using TrendHub.Domain;

namespace TrendHub.Tests.Budget;

/// <summary>Luật ngân sách là hàm thuần → test mọi tình huống không cần DB/Apify.</summary>
public sealed class BudgetPolicyTests
{
    private static readonly ApifyBudgetOptions O = new()
    {
        MonthlyUsd = 4.6m, ManualSoundsMonthlyUsd = 0.5m, ManualVideosMonthlyUsd = 0.25m, SoundRefreshCooldownHours = 6,
    };
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Weekly_run_allowed_when_under_monthly_cap() =>
        Assert.True(BudgetPolicy.Decide(BudgetBucket.WeeklySounds, 0.31m, new(1.00m, 0.3m, null), O, Now).Allowed);

    [Fact]
    public void Any_run_denied_when_it_would_exceed_monthly_cap()
    {
        var d = BudgetPolicy.Decide(BudgetBucket.WeeklySounds, 0.31m, new(4.40m, 0m, null), O, Now);
        Assert.False(d.Allowed);
        Assert.Contains("trần tháng", d.Reason);
    }

    [Fact]
    public void Manual_sounds_denied_when_bucket_cap_reached()
    {
        var d = BudgetPolicy.Decide(BudgetBucket.ManualSounds, 0.10m, new(1.00m, 0.45m, null), O, Now);
        Assert.False(d.Allowed);
        Assert.Contains("nút bấm", d.Reason);
    }

    [Fact]
    public void Manual_sounds_denied_during_cooldown_and_reports_next_time()
    {
        var last = Now.AddHours(-2);
        var d = BudgetPolicy.Decide(BudgetBucket.ManualSounds, 0.10m, new(1.00m, 0.10m, last), O, Now);
        Assert.False(d.Allowed);
        Assert.Equal(last.AddHours(6), d.NextAllowedAt);
    }

    [Fact]
    public void Manual_sounds_allowed_after_cooldown() =>
        Assert.True(BudgetPolicy.Decide(BudgetBucket.ManualSounds, 0.10m, new(1.00m, 0.10m, Now.AddHours(-7)), O, Now).Allowed);

    [Fact]
    public void Weekly_runs_have_no_cooldown() =>
        Assert.True(BudgetPolicy.Decide(BudgetBucket.WeeklySounds, 0.31m, new(1.00m, 0.3m, Now.AddMinutes(-5)), O, Now).Allowed);

    [Theory]
    [InlineData(IngestTrigger.Weekly, true, BudgetBucket.WeeklySounds)]
    [InlineData(IngestTrigger.Manual, true, BudgetBucket.ManualSounds)]
    [InlineData(IngestTrigger.Manual, false, BudgetBucket.ManualVideos)]
    [InlineData(IngestTrigger.Pilot, false, BudgetBucket.Pilot)]
    public void Bucket_mapping(IngestTrigger t, bool isSound, BudgetBucket expected) =>
        Assert.Equal(expected, BudgetPolicy.BucketFor(t, isSound));
}
