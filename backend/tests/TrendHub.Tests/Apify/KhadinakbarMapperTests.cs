using System.Text.Json;
using TrendHub.Domain;
using TrendHub.Infrastructure.Apify.Sounds;

namespace TrendHub.Tests.Apify;

/// <summary>
/// Kiểm tra mapper bằng file mẫu TỔNG HỢP (Fixtures/khadinakbar.synthetic.json — dựng theo tên trường
/// mô tả trên trang actor). Khi có file thật docs/samples/khadinakbar.json, test thứ 2 sẽ tự chạy với nó.
/// </summary>
public sealed class KhadinakbarMapperTests
{
    private static JsonElement[] Load(string path) =>
        JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(path))!;

    [Fact]
    public void Maps_synthetic_items_and_rejects_incomplete_ones()
    {
        var items = Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "khadinakbar.synthetic.json"));
        var rows = items.Select(KhadinakbarMapper.Map).ToList();

        var a = rows[0]!;
        Assert.Equal("7400000000000000001", a.MusicId);
        Assert.Equal(SoundChart.Top50, a.Chart);
        Assert.Equal(1, a.Rank);
        Assert.Equal(3, a.PrevRank);
        Assert.True(a.IsCommerceMusic);
        Assert.Equal(125000, a.UsageCount);

        var b = rows[1]!;                         // số gửi dạng chuỗi + "Viral 50" có dấu cách
        Assert.Equal(SoundChart.Viral50, b.Chart);
        Assert.Equal(7, b.Rank);
        Assert.Equal(8800, b.UsageCount);
        Assert.True(b.IsNew);
        Assert.True(b.IsOriginal);

        Assert.Null(rows[2]);                     // thiếu clipId → không map
    }

    [Fact]
    public void Maps_real_sample_if_present()
    {
        // tests/TrendHub.Tests/bin/Debug/net10.0 → lên 6 cấp tới gốc repo
        var sample = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../docs/samples/khadinakbar.json"));
        if (!File.Exists(sample)) return;         // chưa có file thật → bỏ qua (không fail)

        var items = Load(sample);
        var mapped = items.Select(KhadinakbarMapper.Map).Where(r => r is not null).ToList();
        Assert.NotEmpty(items);
        Assert.True(mapped.Count >= items.Length * 0.9,
            $"Chỉ map được {mapped.Count}/{items.Length} item thật — xem tên trường trong docs/samples/khadinakbar.json");
    }

    [Theory]
    [InlineData("top50", SoundChart.Top50)]
    [InlineData("TOP_50", SoundChart.Top50)]
    [InlineData("Viral 50", SoundChart.Viral50)]
    [InlineData("other", null)]
    public void Parses_chart_names(string raw, SoundChart? expected) =>
        Assert.Equal(expected, KhadinakbarMapper.ParseChart(raw));
}
