using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TrendHub.Api.Endpoints;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure;
using TrendHub.Infrastructure.Persistence;
using TrendHub.Tests.Support;
using static TrendHub.Api.Endpoints.ExportEndpoints;

namespace TrendHub.Tests.Api;

/// <summary>
/// Đồng bộ tăng dần cho hệ thống khác: kéo hết theo từng trang, mỗi video đúng 1 lần;
/// lần sau đi tiếp từ con trỏ đã lưu → chỉ nhận video mới / vừa thấy lại.
/// </summary>
[Collection("db")]
public class ExportEndpointsTests(PostgresFixture fx) : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private WebApplication? _app;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        await fx.ResetAsync();
        var b = WebApplication.CreateBuilder();
        b.WebHost.UseTestServer();
        b.Services.AddDbContext<TrendHubDbContext>(o => DependencyInjection.ConfigureDbContext(o, fx.DataSource));
        _app = b.Build();
        _app.MapExportEndpoints();
        await _app.StartAsync();
        _http = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
    }

    private async Task AddVideosAsync(params (string Id, DateTimeOffset Seen)[] videos)
    {
        await using var db = fx.NewContext();
        foreach (var (id, seen) in videos)
        {
            db.Videos.Add(new Video { VideoId = id, Url = $"https://t/{id}", FirstSeenAt = seen, LastSeenAt = seen });
            db.VideoHashtags.Add(new VideoHashtag { VideoId = id, Tag = "fyp" });
        }
        await db.SaveChangesAsync();
    }

    private static string Url(Cursor? c, int limit) => c is null
        ? $"/api/export/videos?limit={limit}"
        : $"/api/export/videos?limit={limit}&since={Uri.EscapeDataString(c.Since.ToString("o"))}&afterId={c.AfterId}";

    private async Task<(List<string> Ids, Cursor? Next)> PullAllAsync(Cursor? from, int limit)
    {
        var ids = new List<string>();
        var cursor = from;
        for (var guard = 0; guard < 50; guard++)
        {
            var page = await _http.GetFromJsonAsync<ExportPage<VideoExport>>(Url(cursor, limit));
            ids.AddRange(page!.Items.Select(v => v.VideoId));
            cursor = page.Next ?? cursor;      // trang rỗng → giữ con trỏ cũ
            if (!page.HasMore) break;
        }
        return (ids, cursor);
    }

    [Fact]
    public async Task Pages_cover_every_video_exactly_once_even_with_equal_timestamps()
    {
        // 3 video cùng mốc thời gian → phải phân biệt bằng afterId, không mất / không lặp
        await AddVideosAsync(("v1", T0), ("v2", T0), ("v3", T0), ("v4", T0.AddHours(1)), ("v5", T0.AddHours(2)));

        var (ids, next) = await PullAllAsync(null, limit: 2);

        Assert.Equal(["v1", "v2", "v3", "v4", "v5"], ids);
        Assert.Equal("v5", next!.AfterId);
    }

    [Fact]
    public async Task Next_sync_from_saved_cursor_returns_only_new_or_reseen_videos()
    {
        await AddVideosAsync(("v1", T0), ("v2", T0.AddHours(1)));
        var (_, saved) = await PullAllAsync(null, limit: 100);

        // Tuần sau: 1 video mới + v1 được thấy lại (số liệu mới)
        await AddVideosAsync(("v3", T0.AddDays(7)));
        await using (var db = fx.NewContext())
        {
            var v1 = await db.Videos.FindAsync("v1");
            v1!.LastSeenAt = T0.AddDays(7).AddMinutes(5);
            await db.SaveChangesAsync();
        }

        var (ids, _) = await PullAllAsync(saved, limit: 100);
        Assert.Equal(["v3", "v1"], ids);

        var page = await _http.GetFromJsonAsync<ExportPage<VideoExport>>(Url(saved, 100));
        Assert.Equal(["fyp"], page!.Items[0].Hashtags);
    }

    [Fact]
    public async Task Empty_result_has_no_cursor_so_client_keeps_old_one()
    {
        var page = await _http.GetFromJsonAsync<ExportPage<VideoExport>>("/api/export/videos");
        Assert.Empty(page!.Items);
        Assert.False(page.HasMore);
        Assert.Null(page.Next);
    }
}
