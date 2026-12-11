using System.Text.Json;
using TrendHub.Domain;
using TrendHub.Infrastructure.Apify.Videos;

namespace TrendHub.Tests.Apify;

/// <summary>
/// Mapper video trên file mẫu TỔNG HỢP (Fixtures/nextgensda.synthetic.json, dựng theo tên trường của
/// file mẫu thật). Có file thật docs/samples/nextgensda.json (không commit) thì test thứ 2 chạy với nó.
/// </summary>
public sealed class NextgensdaMapperTests
{
    private static JsonElement[] Load(string path) => JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(path))!;

    [Fact]
    public void Maps_synthetic_rows()
    {
        var items = Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "nextgensda.synthetic.json"));
        var rows = items.Select(NextgensdaMapper.Map).ToList();

        var a = rows[0]!;
        Assert.Equal("https://www.tiktok.com/@creator_one/video/7700000000000000001", a.Url);   // link chuẩn, bỏ u_code
        Assert.Equal(18, a.DurationS);
        Assert.Equal(["christmasoutfit", "ootd"], a.Hashtags);                                // chữ thường, bỏ trùng
        Assert.Equal(VideoChannel.Search, a.Channel);
        Assert.Equal("christmas outfit", a.SeedValue);
        Assert.False(a.IsBranded);
        Assert.Equal(800, a.Saves);

        var b = rows[1]!;                         // hợp tác thương hiệu mà isAd = false
        Assert.True(b.IsBranded);
        Assert.False(b.IsAd);
        Assert.Equal(18217379, b.Plays);         // số gửi dạng chuỗi

        var c = rows[2]!;                         // feed: không có duration nhưng KHÔNG phải bài ảnh
        Assert.Equal(VideoChannel.Feed, c.Channel);
        Assert.Null(c.SeedValue);
        Assert.False(c.IsPhoto);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1796900000), c.CreatedAt);   // chỉ có createdTs

        var d = rows[3]!;                         // kênh sound: seed = musicId (trường "sound" là TÊN bài)
        Assert.Equal(VideoChannel.Sound, d.Channel);
        Assert.Equal("7211105586333632514", d.SeedValue);
        Assert.True(d.IsPhoto);                  // duration = 0 đúng bằng 0
        Assert.True(d.IsAd);
        Assert.Equal(["grease"], d.Hashtags);

        Assert.Null(rows[4]);                     // dòng "sound" không phải video
        Assert.False(NextgensdaMapper.IsVideo(items[4]));
        Assert.Null(rows[5]);                     // thiếu id
    }

    [Theory]
    [InlineData("""{"videoCover":"https://p16/a~tplv-x:300:400.heic?x=1","videoDynamicCover":"https://p16/a~tplv-origin.image?x=2"}""",
        "https://p16/a~tplv-origin.image?x=2")]   // HEIC → lấy ảnh gốc
    [InlineData("""{"videoCover":"https://p16/a~tplv-photomode:480:0.webp?x=1","videoDynamicCover":"https://p16/b?x=2"}""",
        "https://p16/a~tplv-photomode:480:0.webp?x=1")]   // WebP xem được → giữ
    [InlineData("""{"videoCover":"https://p16/a.heic?x=1"}""", "https://p16/a.heic?x=1")]   // không có lựa chọn khác
    [InlineData("""{}""", null)]
    public void Picks_browser_friendly_cover(string json, string? expected) =>
        Assert.Equal(expected, NextgensdaMapper.PickCover(JsonDocument.Parse(json).RootElement));

    [Theory]
    [InlineData("""{"id":"1","videoPlayUrl":"https://v/play","videoDownloadUrl":"https://v/dl"}""", "https://v/play")]   // play trước
    [InlineData("""{"id":"1","videoDownloadUrl":"https://v/dl"}""", "https://v/dl")]
    [InlineData("""{"id":"1"}""", null)]
    public void Picks_mp4_link(string json, string? expected) =>
        Assert.Equal(expected, NextgensdaMapper.Map(JsonDocument.Parse(json).RootElement)!.PlayUrl);

    [Fact]
    public void Maps_every_video_row_of_real_sample_when_present()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "docs", "samples", "nextgensda.json");
        if (!File.Exists(path)) return;   // chưa có file mẫu thật → bỏ qua

        var videos = Load(path).Where(NextgensdaMapper.IsVideo).ToList();
        Assert.NotEmpty(videos);
        Assert.All(videos, v =>
        {
            var row = NextgensdaMapper.Map(v);
            Assert.NotNull(row);
            Assert.NotNull(row.CreatedAt);
            Assert.NotNull(row.Plays);
        });
    }
}
