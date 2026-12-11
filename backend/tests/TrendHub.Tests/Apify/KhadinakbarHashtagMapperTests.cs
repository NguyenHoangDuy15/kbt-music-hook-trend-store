using System.Text.Json;
using TrendHub.Infrastructure.Apify.Hashtags;

namespace TrendHub.Tests.Apify;

/// <summary>
/// Mapper hashtag trend: file TỔNG HỢP (Fixtures/khadinakbar-hashtags.synthetic.json) có cả trường
/// snake_case thật lẫn tên dự phòng camelCase, số gửi dạng chuỗi, item thiếu tên.
/// Có file thật docs/samples/khadinakbar-hashtags.json thì test thứ 2 tự chạy với nó.
/// </summary>
public sealed class KhadinakbarHashtagMapperTests
{
    private static JsonElement[] Load(string path) =>
        JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(path))!;

    [Fact]
    public void Maps_synthetic_items_and_rejects_incomplete_ones()
    {
        var rows = Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "khadinakbar-hashtags.synthetic.json"))
            .Select(KhadinakbarHashtagMapper.Map).ToList();

        var a = rows[0]!;
        Assert.Equal("spotifywrapped", a.Name);
        Assert.Equal(1, a.Rank);
        Assert.Equal("fading", a.Stage);
        Assert.Equal(432010, a.PostCount);
        Assert.Equal("Entertainment", a.Industry);         // lấy từ hashtag_industries, không phải industry_name

        var b = rows[1]!;
        Assert.Equal("lunchinmycity", b.Name);              // bỏ '#', chữ thường
        Assert.Equal(571865, b.PostCount);                  // số dạng chuỗi vẫn đọc được
        Assert.False(b.IsPromoted);
        Assert.Null(b.Industry);

        var c = rows[2]!;                                   // tên trường dự phòng camelCase
        Assert.Equal("iworeatie", c.Name);
        Assert.Equal(3, c.Rank);
        Assert.Equal("rising", c.Stage);

        Assert.Null(rows[5]);                               // thiếu tên
        Assert.Null(rows[6]);                               // tên chỉ có '#'
    }

    [Fact]
    public void Maps_real_sample_when_present()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "docs"))) dir = Path.GetDirectoryName(dir);
        var path = dir is null ? null : Path.Combine(dir, "docs", "samples", "khadinakbar-hashtags.json");
        if (path is null || !File.Exists(path)) return;     // file mẫu không commit (.gitignore) → bỏ qua

        var rows = Load(path).Select(KhadinakbarHashtagMapper.Map).ToList();
        Assert.All(rows, r => Assert.NotNull(r));
        Assert.Equal(Enumerable.Range(1, rows.Count), rows.Select(r => r!.Rank));
    }
}
