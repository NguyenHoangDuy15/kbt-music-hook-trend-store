using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analysis;
using TrendHub.Application.Dictionary;
using TrendHub.Domain;
using TrendHub.Domain.Analytics;
using TrendHub.Domain.Core;
using TrendHub.Infrastructure;
using TrendHub.Infrastructure.Analysis;
using TrendHub.Infrastructure.Dictionary;
using TrendHub.Infrastructure.Persistence;
using TrendHub.Tests.Support;

namespace TrendHub.Tests.Analysis;

/// <summary>Bước 8 không cần DB: lời dặn, khuôn JSON, cách tính tiền.</summary>
public sealed class DictionaryUnitTests
{
    [Fact]
    public void Dictionary_schema_requires_every_field_and_uses_anyOf_for_null()
    {
        using var doc = JsonDocument.Parse(DictionaryPrompt.JsonSchema);
        var root = doc.RootElement;
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["name_vi", "definition_vi", "template", "do", "dont"],
            root.GetProperty("required").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal("null", root.GetProperty("properties").GetProperty("template").GetProperty("anyOf")[1].GetProperty("type").GetString());
        Assert.DoesNotContain("\"type\":[", DictionaryPrompt.JsonSchema);
    }

    [Fact]
    public void Parses_entry_and_tolerates_missing_fields()
    {
        var t = DictionaryPrompt.ParseResult("""{"name_vi":" POV nhập vai ","template":"","do":["a"," ",5],"extra":1}""");
        Assert.Equal("POV nhập vai", t.NameVi);
        Assert.Equal("", t.DefinitionVi);
        Assert.Null(t.Template);                // chuỗi rỗng → null
        Assert.Equal(["a"], t.Do);              // bỏ phần tử rỗng / sai kiểu
        Assert.Empty(t.Dont);
    }

    [Fact]
    public void User_text_lists_examples_with_share()
    {
        var b = new EntryBrief(StyleEntryKind.Hook, "hook-pov", "pov", "POV", "POV framing.", 4, 20,
            [new EntryExample("v1", "POV: you\nwoke up", "POV: you [x]", null, "cap", "pov", "skit", "fast", "funny", 12345)]);
        var text = DictionaryPrompt.BuildUserText(b);
        Assert.Contains("4 of 20 analysed (20%)", text);
        Assert.Contains("plays=12,345 | hook=pov | format=skit | pace=fast | emotion=funny", text);
        Assert.Contains("hook line: POV: you woke up", text);   // xuống dòng bị gộp
    }

    [Fact]
    public void Price_counts_cache_and_custom_cache_read()
    {
        // Haiku 5.5: 1M vào thường + 1M ghi cache + 1M đọc cache + 1M ra = 0,10 + 0,125 + 0,01 + 0,50
        Assert.Equal(0.735m, new ClaudePrice(0.10m, 0.50m).Cost(1_000_000, 1_000_000, 1_000_000, 1_000_000));
        // Sonnet 5.5: đọc cache có giá riêng $0,10
        Assert.Equal(0.10m, new ClaudePrice(2m, 10m, 0.10m).Cost(0, 0, 0, 1_000_000));
    }

    [Fact]
    public void Claude_writer_without_key_is_not_ready()
    {
        var caller = new ClaudeJsonCaller(new AnalysisUnitTests.FixedMonitor<ClaudeOptions>(new() { ApiKey = "" }),
            new NoLlmUsageLog(), NullLogger<ClaudeJsonCaller>.Instance);
        var w = new ClaudeDictionaryWriter(new AnalysisUnitTests.FixedMonitor<DictionaryOptions>(new()), caller);
        Assert.Equal(("claude", "claude-sonnet-5-5", false), (w.Name, w.Model, w.IsReady));
        Assert.Contains("ApiKey", w.NotReadyReason);
    }
}

/// <summary>Dựng từ điển trên Postgres thật; AI viết chữ và Python gom cụm là đồ giả.</summary>
[Collection("db")]
public sealed class DictionaryBuildTests(PostgresFixture pg) : IAsyncLifetime
{
    public Task InitializeAsync() => pg.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Week = new(2026, 12, 7);

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeWriter(bool ready = true) : IDictionaryWriter
    {
        public readonly List<EntryBrief> Briefs = [];
        public string Name => "fake";
        public string Model => "fake-writer";
        public bool IsReady => ready;
        public string? NotReadyReason => ready ? null : "không có key";
        public decimal EstimatedUsdPerEntry => 0.01m;
        public Task<EntryText> WriteAsync(EntryBrief brief, CancellationToken ct)
        {
            Briefs.Add(brief);
            return Task.FromResult(new EntryText($"Tên {brief.Label}", "Định nghĩa", "Open with [x]", ["nên 1"], ["tránh 1"], 100, 20, 0.002m));
        }
    }

    /// <summary>Python giả: điểm đầu tiên là "lạc loài", còn lại 1 cụm.</summary>
    private sealed class FakeClusterer : IHookClusterer
    {
        public int Calls;
        public Task<ClusterResult> ClusterAsync(IReadOnlyList<(string VideoId, string Text)> items, CancellationToken ct)
        {
            Calls++;
            var pts = items.Select((x, i) => new ClusterPoint(x.VideoId, Enumerable.Repeat(0.05f, 384).ToArray(), i, -i, i == 0 ? -1 : 0)).ToList();
            return Task.FromResult(new ClusterResult("fake-embed", pts, [new ClusterInfo(0, pts.Count - 1, pts[1].VideoId)]));
        }
    }

    private DictionaryBuildService Service(TrendHubDbContext db, IDictionaryWriter writer, IHookClusterer? clusterer = null) =>
        new(db, writer, clusterer ?? new FakeClusterer(), Options.Create(new DictionaryOptions()), Options.Create(new AnalysisOptions()),
            new Clock(), NullLogger<DictionaryBuildService>.Instance);

    /// <summary>
    /// v1–v4: hook pov · v5–v6: question (chỉ 2 → không thành mục) · v7: other · format skit v1–v6 · nhịp nhanh v1–v3.
    /// Nhạc: m1 thường + có quyền thương mại + hot; m2 là original sound (không được gợi ý).
    /// </summary>
    private async Task SeedAsync()
    {
        await using var db = pg.NewContext();
        db.Sounds.AddRange(
            new Sound { MusicId = "m1", Title = "Song 1", IsOriginal = false, HasCommerceRight = true },
            new Sound { MusicId = "m2", Title = "original sound", IsOriginal = true },
            new Sound { MusicId = "m3", Title = "original sound - someone" });   // cờ null nhưng tên lộ là tiếng gốc
        db.WeeklyHotSounds.Add(new WeeklyHotSound { Week = Week, Rank = 1, MusicId = "m1" });
        for (var i = 1; i <= 7; i++)
        {
            var id = $"v{i}";
            db.Videos.Add(new Video { VideoId = id, Url = $"https://t/{id}", Caption = $"cap {i}", MusicId = i == 4 ? "m3" : i % 2 == 0 ? "m2" : "m1", FirstSeenAt = Now, LastSeenAt = Now });
            db.VideoScores.Add(new VideoScoreWeekly { Week = Week, VideoId = id, Score = i, Plays = i * 1000, Rank = 8 - i, Eligible = true, ComputedAt = Now });
            db.VideoAnalyses.Add(new VideoAnalysis
            {
                VideoId = id, Depth = AnalysisDepth.Full, Model = "fake", PromptVersion = HookTaxonomy.PromptVersion,
                HookTypePrimary = i <= 4 ? "pov" : i <= 6 ? "question" : "other",
                HookText = $"hook {i}", HookTemplate = i <= 4 ? "POV: you [x]" : null,
                Format = i <= 6 ? "skit" : "vlog", AnalyzedAt = Now,
            });
            if (i <= 3)
                db.VideoMediaFeatures.Add(new VideoMediaFeature { VideoId = id, Pacing = Pacing.Fast, ExtractorVersion = "t", ExtractedAt = Now });
        }
        // Kết quả metadata cũ của v1 (kiểu khác) → bị bỏ vì đã có phân tích sâu
        db.VideoAnalyses.Add(new VideoAnalysis
        {
            VideoId = "v1", Depth = AnalysisDepth.Metadata, Model = "fake", PromptVersion = HookTaxonomy.PromptVersion,
            HookTypePrimary = "question", AnalyzedAt = Now.AddDays(1),
        });
        db.StyleDictionaryEntries.Add(new StyleDictionaryEntry { Kind = StyleEntryKind.Hook, Slug = "hook-old", Name = "cũ", UpdatedAt = Now });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Builds_entries_for_labels_with_enough_examples_and_writes_only_changed_ones()
    {
        await SeedAsync();
        var writer = new FakeWriter();
        await using (var db = pg.NewContext())
        {
            var plan = await Service(db, writer).PlanAsync(false, CancellationToken.None);
            Assert.Equal((7, 3, 3, 0.03m), (plan.AnalyzedVideos, plan.Entries, plan.NeedWriting, plan.EstimateUsd));

            var s = await Service(db, writer).RunAsync(false, CancellationToken.None);
            Assert.Equal((3, 3, 0, 0, 0), (s.Entries, s.Written, s.Reused, s.Fallback, s.Failed));
            Assert.Equal((1, 7, 0.006m, 300L), (s.Clusters, s.MapPoints, s.CostUsd, s.InputTokens));
        }

        await using (var db = pg.NewContext())
        {
            var entries = await db.StyleDictionaryEntries.OrderBy(e => e.Slug).ToListAsync();
            Assert.Equal(["format-skit", "hook-pov", "pacing-fast"], entries.Select(e => e.Slug).ToArray());   // hook-old bị xóa
            var pov = entries.Single(e => e.Slug == "hook-pov");
            Assert.Equal((4, "Tên pov", "fake-writer"), (pov.VideoCount, pov.Name, pov.WrittenBy));
            Assert.Equal(["v4", "v3", "v2", "v1"], pov.ExampleVideoIds);   // điểm cao trước
            Assert.Equal(["m1"], pov.SuggestedMusicIds);                    // original sound bị loại (cờ hoặc tên)
            Assert.Equal(2.5, pov.TrendScore);
            Assert.Equal(StyleEntryKind.Pacing, entries.Single(e => e.Slug == "pacing-fast").Kind);

            // Bản đồ: 1 cụm thật + 1 "cụm" lạc loài, 7 vector nhúng (mọi video đều có câu hook)
            var clusters = await db.HookClusters.Include(c => c.Members).Where(c => c.Week == Week).ToListAsync();
            Assert.Equal(2, clusters.Count);
            Assert.Equal(1, clusters.Single(c => c.Label == DictionaryBuildService.NoiseLabel).Size);
            Assert.Equal(7, await db.HookEmbeddings.CountAsync());
        }

        // Chạy lại, không có gì đổi → không gọi AI
        await using (var db = pg.NewContext())
        {
            var s = await Service(db, writer).RunAsync(false, CancellationToken.None);
            Assert.Equal((3, 0, 3, 0m), (s.Entries, s.Written, s.Reused, s.CostUsd));
            Assert.Equal(1, await db.HookClusters.CountAsync(c => c.Label != DictionaryBuildService.NoiseLabel));   // thay, không nhân đôi
        }
        Assert.Equal(3, writer.Briefs.Count);

        // Viết lại hết theo yêu cầu
        await using (var db = pg.NewContext())
            Assert.Equal(3, (await Service(db, writer).RunAsync(true, CancellationToken.None)).Written);
    }

    [Fact]
    public async Task Without_ai_uses_taxonomy_text_and_cluster_failure_does_not_block()
    {
        await SeedAsync();
        await using var db = pg.NewContext();
        var s = await Service(db, new FakeWriter(ready: false), new BrokenClusterer()).RunAsync(false, CancellationToken.None);
        Assert.Equal((3, 0, 3, 0, 0), (s.Entries, s.Written, s.Fallback, s.Clusters, s.MapPoints));
        Assert.Contains("Gom cụm lỗi", s.Note);
        Assert.Contains("Chưa gắn AI", s.Note);
        var pov = await db.StyleDictionaryEntries.SingleAsync(e => e.Slug == "hook-pov");
        Assert.Equal(("POV", "POV: you [x]", null), (pov.Name, pov.Template, pov.WrittenBy));   // tên tiếng Việt + câu mẫu hay gặp nhất
    }

    private sealed class BrokenClusterer : IHookClusterer
    {
        public Task<ClusterResult> ClusterAsync(IReadOnlyList<(string VideoId, string Text)> items, CancellationToken ct) =>
            throw new InvalidOperationException("không có uv");
    }

    [Fact]
    public async Task Usage_log_writes_one_row_per_call_in_its_own_scope()
    {
        var services = new ServiceCollection();
        services.AddDbContext<TrendHubDbContext>(o => DependencyInjection.ConfigureDbContext(o, pg.DataSource));
        await using var sp = services.BuildServiceProvider();
        var log = new LlmUsageLog(sp.GetRequiredService<IServiceScopeFactory>(), new Clock());

        await log.RecordAsync(new LlmCallRecord("hook-full", "claude-haiku-5-5", "v1", 1000, 50, 200, 3000, 0.0001234567m, true), CancellationToken.None);
        await log.RecordAsync(new LlmCallRecord("dictionary", "claude-sonnet-5-5", "hook-pov", 0, 0, 0, 0, 0, false, new string('x', 900)), CancellationToken.None);

        await using var db = pg.NewContext();
        var rows = await db.LlmCalls.OrderBy(c => c.Id).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal((0.000123m, 3000L, Now), (rows[0].CostUsd, rows[0].CacheReadTokens, rows[0].At));
        Assert.Equal((false, 500), (rows[1].Ok, rows[1].Error!.Length));   // lỗi dài bị cắt
    }
}
