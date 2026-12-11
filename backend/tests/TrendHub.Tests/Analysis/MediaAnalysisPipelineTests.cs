using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analysis;
using TrendHub.Domain;
using TrendHub.Domain.Analytics;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure.Analysis;
using TrendHub.Infrastructure.Persistence;
using TrendHub.Tests.Support;

namespace TrendHub.Tests.Analysis;

/// <summary>
/// Cả chuỗi Bước 7 trên Postgres thật, mọi thứ bên ngoài là đồ giả:
/// CDN video giả → S3 trong bộ nhớ → ffmpeg/Whisper giả → "phích cắm" AI giả → dọn file hết hạn.
/// </summary>
[Collection("db")]
public sealed class MediaAnalysisPipelineTests(PostgresFixture pg) : IAsyncLifetime
{
    public Task InitializeAsync() => pg.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Week = new(2026, 12, 7);   // thứ 2, tuần ISO 50

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset At = Now;
        public override DateTimeOffset GetUtcNow() => At;
    }

    /// <summary>"expired" → 403; "photo" → audio/mp4 (bài ảnh); còn lại → video/mp4.</summary>
    private sealed class FakeCdn : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            var url = req.RequestUri!.AbsoluteUri;
            if (url.Contains("expired")) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            var content = new ByteArrayContent(new byte[2048]);
            content.Headers.ContentType = new MediaTypeHeaderValue(url.Contains("photo") ? "audio/mp4" : "video/mp4");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class Factory(HttpMessageHandler h) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(h, disposeHandler: false);
    }

    /// <summary>ffmpeg giả: video 10s, 8 lần cắt (0,8 lần/giây → nhanh), 2 khung hình, có tiếng.</summary>
    private sealed class FakeExtractor : IMediaExtractor
    {
        public async Task<ExtractedMedia> ExtractAsync(string mp4Path, string workDir, CancellationToken ct)
        {
            Assert.True(File.Exists(mp4Path));   // MP4 đã được kéo từ S3 về file tạm
            var frames = new List<(double, string)>();
            for (var i = 0; i < 2; i++)
            {
                var p = Path.Combine(workDir, $"f{i}.jpg");
                await File.WriteAllBytesAsync(p, [0xFF, 0xD8, (byte)i], ct);
                frames.Add((i * 0.5, p));
            }
            var wav = Path.Combine(workDir, "audio.wav");
            await File.WriteAllBytesAsync(wav, [1, 2, 3], ct);
            return new ExtractedMedia(10, [1, 2, 3, 4, 5, 6, 7, 8], frames, wav);
        }
    }

    private sealed class FakeTranscriber : ITranscriber
    {
        public Task<IReadOnlyList<TranscriptSegment>> TranscribeAsync(string wavPath, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TranscriptSegment>>([
                new(0, 1.2, " Stop scrolling"), new(1.2, 2, " [Music]"), new(3.5, 4, " buy now"),
            ]);
    }

    /// <summary>Phích AI giả: trả nhãn "bẩn" để kiểm tra service chuẩn hóa trước khi lưu.</summary>
    private sealed class FakeAnalyzer : IHookAnalyzer
    {
        public readonly List<HookInput> Inputs = [];
        public string Name => "fake";
        public string Model => "fake-1";
        public bool IsReady => true;
        public string? NotReadyReason => null;
        public decimal EstimatedUsdPerVideo => 0.001m;
        public Task<HookResult> AnalyzeAsync(HookInput input, CancellationToken ct)
        {
            Inputs.Add(input);
            if (input.VideoId == "v5") throw new HttpRequestException("hết lượt");   // AI lỗi 1 video → đi tiếp
            return Task.FromResult(new HookResult("Bold Claim", ["question", "made_up"], "Stop scrolling", "Stop [action]",
                "SPOKEN", "Podcast", "closeup", null, "background", "informative", "buy", "beauty", "DRY SKIN?", 1.4, "{}",
                InputTokens: 100, OutputTokens: 10, CostUsd: 0.001m));
        }
    }

    private static IOptions<AnalysisOptions> Opt(int metadata = 0) =>
        Options.Create(new AnalysisOptions { MetadataMaxPerRun = metadata, DownloadParallelism = 2, PrepareParallelism = 2 });

    private async Task SeedAsync()
    {
        await using var db = pg.NewContext();
        // 30 video có hạng → top 10% = 3 video (v1, v2, v3)
        for (var i = 1; i <= 30; i++)
        {
            var id = $"v{i}";
            var url = i switch { 2 => "https://cdn.test/photo.mp4", 3 => "https://cdn.test/expired.mp4", _ => $"https://cdn.test/{id}.mp4" };
            db.Videos.Add(new Video { VideoId = id, Url = "u", Caption = $"cap {i}", PlayUrl = url, FirstSeenAt = Now, LastSeenAt = Now });
            db.VideoScores.Add(new VideoScoreWeekly { Week = Week, VideoId = id, Rank = i, Eligible = true, ComputedAt = Now });
        }
        db.VideoHashtags.Add(new VideoHashtag { VideoId = "v1", Tag = "skincare" });
        await db.SaveChangesAsync();
    }

    private static MediaDownloadService Download(TrendHubDbContext db, MemoryStore store, FakeCdn cdn, Clock clock) =>
        new(db, store, new Factory(cdn), Opt(), clock, NullLogger<MediaDownloadService>.Instance);

    private static MediaPrepareService Prepare(TrendHubDbContext db, MemoryStore store, Clock clock) =>
        new(db, store, new FakeExtractor(), new FakeTranscriber(), Opt(), clock, NullLogger<MediaPrepareService>.Instance);

    private static HookAnalyzeService Analyze(TrendHubDbContext db, MemoryStore store, IHookAnalyzer ai, Clock clock, int metadata = 0) =>
        new(db, store, ai, Opt(metadata), clock, NullLogger<HookAnalyzeService>.Instance);

    [Fact]
    public async Task Downloads_top_videos_prepares_media_and_skips_ai_when_nothing_is_plugged_in()
    {
        await SeedAsync();
        var store = new MemoryStore();
        var cdn = new FakeCdn();
        var clock = new Clock();

        await using (var db = pg.NewContext())
        {
            var d = await Download(db, store, cdn, clock).RunAsync(CancellationToken.None);
            Assert.Equal(new MediaDownloadSummary(Week, 3, 1, 1, 1, 2048), d);   // v1 tải được, v2 bài ảnh, v3 hết hạn
            var asset = await db.MediaAssets.SingleAsync();
            Assert.Equal(("videos/2026/50/v1.mp4", MediaKind.Mp4), (asset.StorageKey, asset.Kind));
            Assert.Equal(Now.AddDays(30), asset.DeleteAfter);

            // Lần 2: chỉ thử lại 2 video chưa có, không tải lại v1
            var d2 = await Download(db, store, cdn, clock).RunAsync(CancellationToken.None);
            Assert.Equal((2, 0), (d2.Candidates, d2.Downloaded));
            Assert.Equal(5, cdn.Calls);
        }

        await using (var db = pg.NewContext())
        {
            var p = await Prepare(db, store, clock).RunAsync(CancellationToken.None);
            Assert.Equal(new MediaPrepareSummary(1, 1, 0, 1, 1, 0, 0), p);
            var f = await db.VideoMediaFeatures.SingleAsync();
            Assert.Equal((8, 0.8, Pacing.Fast), (f.CutCount, f.CutsPerSec!.Value, f.Pacing!.Value));
            Assert.Equal("Stop scrolling buy now", f.Transcript);         // [Music] bị bỏ
            Assert.Equal("Stop scrolling", f.Transcript03s);              // chỉ câu bắt đầu trước giây 3
            Assert.Equal(["frames/v1/00.jpg", "frames/v1/01.jpg"], f.FrameKeys);
            Assert.True(store.Files.ContainsKey("frames/v1/01.jpg"));
            Assert.All(await db.MediaAssets.Where(a => a.Kind == MediaKind.Frame).ToListAsync(),
                a => Assert.Equal(Now.AddDays(30), a.DeleteAfter));       // khung hình sống cùng MP4

            Assert.Equal(0, (await Prepare(db, store, clock).RunAsync(CancellationToken.None)).Candidates);   // không làm lại
        }

        await using (var db = pg.NewContext())
        {
            var a = await Analyze(db, store, new NoHookAnalyzer(), clock).RunAsync(CancellationToken.None);
            Assert.False(a.Ready);
            Assert.Equal("none", a.Analyzer);
            Assert.Equal(0, await db.VideoAnalyses.CountAsync());
        }
    }

    [Fact]
    public async Task Plugged_in_analyzer_gets_frames_and_results_are_normalized()
    {
        await SeedAsync();
        var store = new MemoryStore();
        var clock = new Clock();
        await using (var db = pg.NewContext())
        {
            await Download(db, store, new FakeCdn(), clock).RunAsync(CancellationToken.None);
            await Prepare(db, store, clock).RunAsync(CancellationToken.None);
        }

        var ai = new FakeAnalyzer();
        await using (var db = pg.NewContext())
        {
            // 1 video sâu (v1) + 4 video metadata (v2..v5 theo hạng; v5 lỗi)
            var r = await Analyze(db, store, ai, clock, metadata: 4).RunAsync(CancellationToken.None);
            Assert.Equal(new HookAnalyzeSummary("fake", true, 1, 4, 4, 1, "Lỗi đầu tiên: hết lượt", 400, 40, 0.004m), r);   // cộng tiền 4 video thành công

            var full = ai.Inputs.Single(i => i.Depth == AnalysisDepth.Full);
            Assert.Equal(("v1", 2, "Stop scrolling buy now"), (full.VideoId, full.Frames.Count, full.Transcript));
            Assert.Equal(["skincare"], full.Hashtags);
            Assert.All(ai.Inputs.Where(i => i.Depth == AnalysisDepth.Metadata), i => Assert.Empty(i.Frames));

            var saved = await db.VideoAnalyses.SingleAsync(x => x.VideoId == "v1");
            Assert.Equal(("bold_claim", "other", "spoken"), (saved.HookTypePrimary, saved.Format, saved.HookModality));
            Assert.Equal(["question", "other"], saved.HookTypesSecondary);
            Assert.Equal((1.0, "fake-1", HookTaxonomy.PromptVersion), (saved.Confidence!.Value, saved.Model, saved.PromptVersion));
            Assert.Equal((0.8, "Stop scrolling"), (saved.CutsPerSec!.Value, saved.Transcript03s));
            Assert.False(await db.VideoAnalyses.AnyAsync(x => x.VideoId == "v5"));

            // Lần 2: chỉ còn v5 (lỗi lần trước) chưa có kết quả → gửi lại đúng v5 (+ video metadata kế tiếp)
            ai.Inputs.Clear();
            await Analyze(db, store, ai, clock, metadata: 1).RunAsync(CancellationToken.None);
            Assert.Equal(["v5"], ai.Inputs.Select(i => i.VideoId));
        }
    }

    [Fact]
    public async Task Retention_deletes_expired_media_but_keeps_covers_and_features()
    {
        await SeedAsync();
        var store = new MemoryStore();
        var clock = new Clock();
        await using (var db = pg.NewContext())
        {
            await Download(db, store, new FakeCdn(), clock).RunAsync(CancellationToken.None);
            await Prepare(db, store, clock).RunAsync(CancellationToken.None);
            db.MediaAssets.Add(new MediaAsset { VideoId = "v1", Kind = MediaKind.Cover, StorageKey = "covers/video/v1.jpg", Bytes = 9, CreatedAt = Now });
            await store.PutAsync("covers/video/v1.jpg", [1], "image/jpeg", CancellationToken.None);
            await db.SaveChangesAsync();
        }

        await using (var db = pg.NewContext())
        {
            Assert.Equal(0, (await new RetentionService(db, store, clock, NullLogger<RetentionService>.Instance)
                .RunAsync(CancellationToken.None)).Deleted);   // chưa tới hạn

            clock.At = Now.AddDays(31);
            var r = await new RetentionService(db, store, clock, NullLogger<RetentionService>.Instance).RunAsync(CancellationToken.None);
            Assert.Equal(3, r.Deleted);                                         // 1 MP4 + 2 khung hình
            Assert.Equal(["covers/video/v1.jpg"], store.Files.Keys);
            Assert.Equal(MediaKind.Cover, (await db.MediaAssets.SingleAsync()).Kind);
            Assert.Equal(1, await db.VideoMediaFeatures.CountAsync());         // kết quả đo giữ mãi
        }
    }
}
