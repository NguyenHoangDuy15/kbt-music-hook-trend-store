using System.Text.Json;
using TrendHub.Application.Analysis;
using TrendHub.Domain;

namespace TrendHub.Tests.Analysis;

/// <summary>Hàm thuần của Bước 7: bộ nhãn, khuôn JSON, nhịp, lọc lời Whisper, độ chính xác.</summary>
public sealed class AnalysisUnitTests
{
    [Theory]
    [InlineData("Bold Claim", "bold_claim")]
    [InlineData("curiosity-gap", "curiosity_gap")]
    [InlineData("totally_new_hook", "other")]     // AI bịa nhãn → "other", không lưu nhãn lạ
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void Normalizes_hook_labels(string? raw, string? expected) => Assert.Equal(expected, HookTaxonomy.NormalizeHook(raw));

    [Fact]
    public void Normalizes_formats_and_options()
    {
        Assert.Equal("talking_head", HookTaxonomy.NormalizeFormat("Talking Head"));
        Assert.Equal("other", HookTaxonomy.NormalizeFormat("podcast"));
        Assert.Equal("closeup", HookTaxonomy.NormalizeOption("CloseUp", HookTaxonomy.ShotScales));
        Assert.Null(HookTaxonomy.NormalizeOption("drone", HookTaxonomy.ShotScales));   // trường phụ lạ → null
    }

    [Fact]
    public void Taxonomy_matches_plan_counts_and_slugs_are_unique()
    {
        Assert.Equal(12, HookTaxonomy.Hooks.Count(h => h.Group == "spoken"));
        Assert.Equal(6, HookTaxonomy.Hooks.Count(h => h.Group == "visual"));
        Assert.Equal(2, HookTaxonomy.Hooks.Count(h => h.Group == "audio"));
        Assert.Equal(13, HookTaxonomy.Formats.Count);
        var all = HookTaxonomy.Hooks.Select(h => h.Slug).Concat(HookTaxonomy.Formats.Select(f => f.Slug)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, s => Assert.Equal(s, HookTaxonomy.Slugify(s)));   // slug đã ở dạng chuẩn
    }

    [Fact]
    public void Schema_is_strict_and_lists_every_label()
    {
        using var doc = JsonDocument.Parse(HookPrompt.JsonSchema);
        var root = doc.RootElement;
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        var props = root.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet();
        var required = root.GetProperty("required").EnumerateArray().Select(x => x.GetString()).ToHashSet();
        Assert.Equal(props, required!);   // mọi trường đều bắt buộc (AI dùng null khi không có)
        var hooks = root.GetProperty("properties").GetProperty("hook_type_primary").GetProperty("enum")
            .EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Equal(HookTaxonomy.Hooks.Count + 1, hooks.Count);   // + "other"
        Assert.Contains("other", hooks);
        Assert.Contains("callout_stop_scroll", HookPrompt.System);

        // Trường có thể null viết bằng anyOf [..., {"type":"null"}] (không dùng mảng "type"), dạng Claude chắc chắn nhận
        var pov = root.GetProperty("properties").GetProperty("pov").GetProperty("anyOf");
        Assert.Equal("null", pov[1].GetProperty("type").GetString());
        Assert.Contains("first_person", pov[0].GetProperty("enum").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("\"type\":[", HookPrompt.JsonSchema);
    }

    [Fact]
    public void Claude_plug_without_key_is_not_ready_and_never_calls()
    {
        var ai = new TrendHub.Infrastructure.Analysis.ClaudeHookAnalyzer(
            new FixedMonitor(new TrendHub.Infrastructure.Analysis.ClaudeOptions { ApiKey = " " }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TrendHub.Infrastructure.Analysis.ClaudeHookAnalyzer>.Instance);
        Assert.Equal(("claude", "claude-haiku-5-5", false), (ai.Name, ai.Model, ai.IsReady));
        Assert.Contains("ApiKey", ai.NotReadyReason);
        Assert.Equal(0.002m, ai.EstimatedUsdPerVideo);
    }

    [Fact]
    public void Parses_ai_json_and_tolerates_bad_fields()
    {
        var json = """
            {"hook_type_primary":"callout_stop_scroll","hook_types_secondary":["question",3],
             "hook_text":"Stop buying this if you have dry skin","hook_template":"Stop buying [product] if you have [problem]",
             "hook_modality":"spoken","format":"talking_head","shot_scale":"closeup","pov":"second_person",
             "music_role":"background","emotion":"informative","cta_type":"buy","product_category":"skincare",
             "on_screen_text":"DRY SKIN?","confidence":"high"}
            """;
        var r = HookPrompt.ParseResult(json);
        Assert.Equal("callout_stop_scroll", r.HookTypePrimary);
        Assert.Equal(["question"], r.HookTypesSecondary);   // phần tử sai kiểu bị bỏ
        Assert.Null(r.Confidence);                          // "high" không phải số → null, không ném lỗi
        Assert.Equal(json, r.RawJson);
    }

    [Fact]
    public void User_text_differs_by_depth()
    {
        var full = new HookInput("v", AnalysisDepth.Full, "cap", ["ootd"], "song", true, 18, null, 0.5,
            [new HookFrame(0, [1]), new HookFrame(0.5, [2])]);
        var text = HookPrompt.BuildUserText(full);
        Assert.Contains("full (2 frames", text);
        Assert.Contains("(no speech detected)", text);
        Assert.Contains("#ootd", text);
        Assert.Contains("creator's original sound", text);
        var meta = HookPrompt.BuildUserText(full with { Depth = AnalysisDepth.Metadata, Frames = [] });
        Assert.Contains("metadata only", meta);
        Assert.DoesNotContain("Transcript", meta);
    }

    [Theory]
    [InlineData(0.1, Pacing.Slow)]
    [InlineData(0.25, Pacing.Medium)]
    [InlineData(0.59, Pacing.Medium)]
    [InlineData(0.6, Pacing.Fast)]
    [InlineData(null, null)]
    public void Classifies_pacing(double? cps, Pacing? expected) => Assert.Equal(expected, MediaMath.ClassifyPacing(cps, 0.25, 0.6));

    [Fact]
    public void Cleans_whisper_noise_and_measures_speech()
    {
        var segs = MediaMath.CleanSegments([
            new TranscriptSegment(0, 1.5, " Stop scrolling!"),
            new TranscriptSegment(1.5, 2, " [MUSIC]"),
            new TranscriptSegment(2, 3, " (upbeat music)"),
            new TranscriptSegment(3, 3.5, " ♪ I wore a tie ♪"),   // lời hát (lipsync), không phải lời nói
            new TranscriptSegment(3.5, 6, " You need this."),
        ]);
        Assert.Equal(["Stop scrolling!", "You need this."], segs.Select(s => s.Text));
        Assert.Equal("Stop scrolling! You need this.", MediaMath.JoinText(segs));
        Assert.Equal(0.6, MediaMath.SpeechRatio(segs, 5));   // 1,5s + 1,5s (cắt ở giây 5) / 5s
        Assert.Null(MediaMath.JoinText([]));
    }

    [Fact]
    public void Computes_accuracy_only_on_labeled_fields()
    {
        var report = HookAccuracy.Compute([
            new LabelPair("1", "question", "question", "talking_head", "talking_head"),
            new LabelPair("2", "pov", "storytime", "skit", "skit"),
            new LabelPair("3", "pov", "storytime", null, "vlog"),        // người chưa gắn format → không tính format
            new LabelPair("4", null, "question", "vlog", "tutorial_demo"), // chưa gắn hook → không tính hook
        ]);
        Assert.Equal((3, 1, 0.333), (report.HookCompared, report.HookCorrect, report.HookAccuracy!.Value));
        Assert.Equal((3, 2, 0.667), (report.FormatCompared, report.FormatCorrect, report.FormatAccuracy!.Value));
        Assert.Equal(new Confusion("pov", "storytime", 2), report.TopConfusions.Single());
        Assert.Null(HookAccuracy.Compute([]).HookAccuracy);
    }

    private sealed class FixedMonitor(TrendHub.Infrastructure.Analysis.ClaudeOptions value)
        : Microsoft.Extensions.Options.IOptionsMonitor<TrendHub.Infrastructure.Analysis.ClaudeOptions>
    {
        public TrendHub.Infrastructure.Analysis.ClaudeOptions CurrentValue => value;
        public TrendHub.Infrastructure.Analysis.ClaudeOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<TrendHub.Infrastructure.Analysis.ClaudeOptions, string?> listener) => null;
    }
}
