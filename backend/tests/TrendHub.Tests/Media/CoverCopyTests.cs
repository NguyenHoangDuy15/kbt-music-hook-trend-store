using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrendHub.Application.Media;
using TrendHub.Domain;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure.Media;
using SkiaSharp;
using TrendHub.Tests.Support;

namespace TrendHub.Tests.Media;

/// <summary>Chép ảnh bìa: S3 giả (bộ nhớ) + CDN giả, DB Postgres thật.</summary>
[Collection("db")]
public sealed class CoverCopyTests(PostgresFixture pg) : IAsyncLifetime
{
    public Task InitializeAsync() => pg.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    private sealed class MemoryStore : IMediaStore
    {
        public readonly ConcurrentDictionary<string, (byte[] Bytes, string Type)> Files = new();
        public Task PutAsync(string key, byte[] content, string contentType, CancellationToken ct)
        {
            Files[key] = (content, contentType);
            return Task.CompletedTask;
        }
        public Task<StoredFile?> GetAsync(string key, CancellationToken ct) => Task.FromResult(
            Files.TryGetValue(key, out var f) ? new StoredFile(new MemoryStream(f.Bytes), f.Type, f.Bytes.Length) : null);
    }

    /// <summary>Ảnh PNG 720×960 thật (dựng bằng SkiaSharp) để kiểm tra thu nhỏ.</summary>
    private static readonly byte[] BigPng = MakePng(720, 960);

    private static byte[] MakePng(int w, int h)
    {
        using var bmp = new SKBitmap(w, h);
        bmp.Erase(SKColors.OrangeRed);
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    /// <summary>
    /// CDN giả: link chứa "expired" → 403 (giống link TikTok hết hạn); "heic" → ảnh HEIC (đọc không được);
    /// còn lại trả ảnh PNG 720×960.
    /// </summary>
    private sealed class FakeCdn : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            if (req.RequestUri!.AbsoluteUri.Contains("expired"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            var heic = req.RequestUri.AbsoluteUri.Contains("heic");
            var content = new ByteArrayContent(heic ? [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p'] : BigPng);
            content.Headers.ContentType = new MediaTypeHeaderValue(heic ? "image/heic" : "image/png");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class Factory(HttpMessageHandler h) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(h, disposeHandler: false);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private CoverCopyService NewService(TrendHub.Infrastructure.Persistence.TrendHubDbContext db, IMediaStore store, FakeCdn cdn) =>
        new(db, store, new Factory(cdn), Options.Create(new CoverCopyOptions()), new FixedClock(),
            NullLogger<CoverCopyService>.Instance);

    [Fact]
    public async Task Copies_new_covers_skips_expired_and_second_run_only_retries_failures()
    {
        await using (var db = pg.NewContext())
        {
            db.Videos.AddRange(
                new Video { VideoId = "v-ok", Url = "u", CoverUrl = "https://cdn.test/v-ok.jpeg", FirstSeenAt = Now, LastSeenAt = Now },
                new Video { VideoId = "v-old", Url = "u", CoverUrl = "https://cdn.test/expired.jpeg", FirstSeenAt = Now, LastSeenAt = Now },
                new Video { VideoId = "v-heic", Url = "u", CoverUrl = "https://cdn.test/x.heic", FirstSeenAt = Now, LastSeenAt = Now },
                new Video { VideoId = "v-none", Url = "u", CoverUrl = null, FirstSeenAt = Now, LastSeenAt = Now });
            db.Sounds.Add(new Sound { MusicId = "m1", CoverUrl = "https://cdn.test/m1.jpeg", FirstSeen = Now, LastSeen = Now });
            await db.SaveChangesAsync();
        }

        var store = new MemoryStore();
        var cdn = new FakeCdn();
        await using (var db = pg.NewContext())
        {
            var r = await NewService(db, store, cdn).RunAsync(CancellationToken.None);
            // v-ok + m1 chép được; v-old hết hạn, v-heic không đọc được
            Assert.Equal((4, 2, 2), (r.Candidates, r.Copied, r.Failed));
        }

        await using (var db = pg.NewContext())
        {
            Assert.Equal("covers/video/v-ok.jpg", (await db.Videos.SingleAsync(v => v.VideoId == "v-ok")).CoverKey);
            Assert.Null((await db.Videos.SingleAsync(v => v.VideoId == "v-old")).CoverKey);
            Assert.Equal("covers/sound/m1.jpg", (await db.Sounds.SingleAsync()).CoverKey);
            var asset = await db.MediaAssets.SingleAsync();   // chỉ video có dòng media_asset
            Assert.Equal((MediaKind.Cover, null as DateTimeOffset?), (asset.Kind, asset.DeleteAfter));
            Assert.Equal(64, asset.Sha256!.Length);
            var stored = store.Files["covers/video/v-ok.jpg"];
            Assert.Equal("image/jpeg", stored.Type);
            Assert.Equal(stored.Bytes.Length, asset.Bytes);
            using var thumb = SKBitmap.Decode(stored.Bytes);     // đã thu nhỏ về rộng 360, giữ tỉ lệ 3:4
            Assert.Equal((360, 480), (thumb.Width, thumb.Height));

            // Lần 2: chỉ thử lại ảnh lỗi, không tải lại ảnh đã có
            var r2 = await NewService(db, store, cdn).RunAsync(CancellationToken.None);
            Assert.Equal(new CoverCopySummary(2, 0, 2, 0), r2);
            Assert.Equal(6, cdn.Calls);
        }
    }
}
