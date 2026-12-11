using Microsoft.Extensions.Configuration;
using TrendHub.Infrastructure.Apify;

namespace TrendHub.Tests.Apify;

/// <summary>
/// Lỗi thật lần chạy đầu: binder của .NET NỐI mảng trong cấu hình vào giá trị khởi tạo của thuộc tính,
/// nên trendingCharts thành [top50, viral50, top50, viral50] và Apify trả 400 (duplicate items).
/// </summary>
public sealed class ApifyOptionsBindingTests
{
    private static ApifyOptions Bind(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build()
            .GetSection(ApifyOptions.Section).Get<ApifyOptions>() ?? new ApifyOptions();

    [Fact]
    public void Charts_from_config_are_not_appended_to_defaults()
    {
        var o = Bind(new()
        {
            ["Apify:SoundActor:Charts:0"] = "top50",
            ["Apify:SoundActor:Charts:1"] = "viral50",
        });
        Assert.Equal(["top50", "viral50"], o.SoundActor.EffectiveCharts);
    }

    [Fact]
    public void Charts_fall_back_to_defaults_and_drop_duplicates()
    {
        Assert.Equal(SoundActorOptions.DefaultCharts, Bind(new()).SoundActor.EffectiveCharts);

        var dup = Bind(new()
        {
            ["Apify:SoundActor:Charts:0"] = "top50",
            ["Apify:SoundActor:Charts:1"] = "top50",
        });
        Assert.Equal(["top50"], dup.SoundActor.EffectiveCharts);
    }
}
