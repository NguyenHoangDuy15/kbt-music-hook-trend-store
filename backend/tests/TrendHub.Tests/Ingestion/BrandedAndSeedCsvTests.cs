using TrendHub.Application.Ingestion;
using TrendHub.Domain;

namespace TrendHub.Tests.Ingestion;

/// <summary>Hàm thuần BrandedContent: nhận ra video hợp tác thương hiệu (#ad, #...partner, Promoted Music) để loại khỏi xếp hạng.</summary>
public sealed class BrandedContentTests
{
    [Theory]
    [InlineData("jcppartner")]
    [InlineData("#Ad")]
    [InlineData("sponsored")]
    [InlineData("nikeambassador")]
    [InlineData("TikTokShop")]
    [InlineData("tiktokshopholidayhaul")]
    public void Flags_commercial_hashtags(string tag) => Assert.True(BrandedContent.Detect([tag], null));

    [Theory]
    [InlineData("salad")]          // đuôi "ad" không được tính
    [InlineData("dad")]
    [InlineData("partners")]
    [InlineData("christmas")]
    public void Ignores_normal_hashtags(string tag) => Assert.False(BrandedContent.Detect([tag], null));

    [Fact]
    public void Flags_promoted_music_title() => Assert.True(BrandedContent.Detect([], "Promoted Music"));
}

/// <summary>Đọc file CSV seed nhập tay (POST /api/seeds/import): bỏ dòng trống/comment, báo lỗi theo số dòng.</summary>
public sealed class SeedCsvTests
{
    [Fact]
    public void Parses_full_csv_with_header()
    {
        var (rows, errors) = SeedCsv.Parse("kind,value,source,rank\nHashtag,#Christmas,Manual,1\nKeyword,Morning Routine,Snowball,2\n");
        Assert.Empty(errors);
        Assert.Equal([new SeedCsv.SeedRow(SeedKind.Hashtag, "christmas", SeedSource.Manual, 1),
                      new SeedCsv.SeedRow(SeedKind.Keyword, "morning routine", SeedSource.Snowball, 2)], rows);
    }

    [Fact]
    public void Parses_pasted_list_and_ranks_by_line_order()
    {
        var (rows, _) = SeedCsv.Parse("#christmas\r\n#ugly sweater\n\nwinter outfit\n#Christmas\n");
        Assert.Equal(["christmas", "ugly sweater", "winter outfit"], rows.Select(r => r.Value));   // bỏ trùng
        Assert.Equal([1, 2, 3], rows.Select(r => r.Rank!.Value));
        Assert.Equal(SeedKind.Keyword, rows[2].Kind);
    }

    [Fact]
    public void Rejects_sound_seeds_and_garbage()
    {
        var (rows, errors) = SeedCsv.Parse("Sound,7211105586333632514\nfoo,bar,baz\n");
        Assert.Empty(rows);
        Assert.Equal(2, errors.Count);
    }
}
