using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TrendHub.Domain;

namespace TrendHub.Application.Analysis;

/// <summary>
/// Lời dặn + khuôn JSON DÙNG CHUNG cho mọi phích AI. Phích nào cũng gửi đúng 3 thứ này
/// (System, BuildUserText, JsonSchema) + ảnh → kết quả các AI so sánh được với nhau.
/// System KHÔNG chứa gì thay đổi theo video → AI nào có prompt caching thì cache được.
/// </summary>
public static class HookPrompt
{
    public static string System { get; } = BuildSystem();

    private static string BuildSystem()
    {
        var sb = new StringBuilder();
        sb.AppendLine("""
            You analyze the opening of US TikTok videos for a library of content hooks used by video creators.
            The "hook" is what happens in the first 3 seconds to stop the viewer from scrolling.
            You receive up to 6 frames from 0-3s (in time order), the speech transcript of the first seconds,
            the caption, hashtags, sound, and the measured number of scene cuts per second.
            Read any on-screen text from the frames yourself.

            Rules:
            - Choose labels ONLY from the lists below. If nothing fits, use "other". Never invent labels.
            - hook_type_primary: the single strongest hook. hook_types_secondary: other hooks also present (may be empty).
            - hook_text: the hook as said or shown, verbatim in the original language (null if there is none).
            - hook_template: hook_text rewritten as a reusable fill-in-the-blank template with [slots],
              e.g. "Stop buying [product] if you have [problem]".
            - confidence: 0 to 1, how sure you are about hook_type_primary.
            - If information is missing (e.g. metadata only, no frames), still answer from what you have and lower confidence.
            """);
        sb.AppendLine("Hook types:");
        foreach (var h in HookTaxonomy.Hooks) sb.AppendLine($"- {h.Slug} ({h.Group}): {h.Definition}");
        sb.AppendLine("Formats:");
        foreach (var f in HookTaxonomy.Formats) sb.AppendLine($"- {f.Slug}: {f.Definition}");
        return sb.ToString();
    }

    /// <summary>Phần chữ gửi kèm ảnh cho 1 video (dữ liệu, không phải lệnh).</summary>
    public static string BuildUserText(HookInput i)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(i.Depth == AnalysisDepth.Full
            ? $"Analysis depth: full ({i.Frames.Count} frames attached, in time order)."
            : "Analysis depth: metadata only (no frames, no transcript).");
        if (i.Frames.Count > 0)
            sb.AppendLine("Frame times (s): " + string.Join(", ", i.Frames.Select(f => f.AtSeconds.ToString("0.0", inv))));
        sb.AppendLine($"Caption: {i.Caption ?? "(none)"}");
        sb.AppendLine($"Hashtags: {(i.Hashtags.Count == 0 ? "(none)" : string.Join(' ', i.Hashtags.Select(t => "#" + t)))}");
        sb.AppendLine($"Sound: {i.SoundTitle ?? "(unknown)"}{(i.SoundIsOriginal == true ? " (creator's original sound)" : "")}");
        if (i.DurationS is { } d) sb.AppendLine($"Duration: {d.ToString("0", inv)}s");
        if (i.Depth == AnalysisDepth.Full)
        {
            sb.AppendLine($"Transcript of first seconds: {i.Transcript ?? "(no speech detected)"}");
            if (i.CutsPerSec is { } c) sb.AppendLine($"Scene cuts per second: {c.ToString("0.00", inv)}");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Khuôn JSON (JSON Schema) của <see cref="HookResult"/>. Claude (structured outputs) và Gemini (responseSchema)
    /// đều nhận khuôn dạng này → trả về đúng trường, đúng nhãn.
    /// </summary>
    public static string JsonSchema { get; } = BuildSchema().ToJsonString();

    private static JsonObject BuildSchema()
    {
        static JsonObject Enum(IEnumerable<string> values) =>
            new() { ["type"] = "string", ["enum"] = new JsonArray(values.Select(v => (JsonNode)v).ToArray()) };
        // "Có thể null" viết bằng anyOf [kiểu, null]: dạng structured outputs của Claude chắc chắn nhận.
        static JsonObject OrNull(JsonObject schema) =>
            new() { ["anyOf"] = new JsonArray(schema, new JsonObject { ["type"] = "null" }) };
        static JsonObject NullableString() => OrNull(new JsonObject { ["type"] = "string" });
        static JsonObject NullableEnum(IEnumerable<string> values) => OrNull(Enum(values));

        var hooks = HookTaxonomy.Hooks.Select(h => h.Slug).Append(HookTaxonomy.Other).ToArray();
        var formats = HookTaxonomy.Formats.Select(f => f.Slug).Append(HookTaxonomy.Other).ToArray();
        var props = new JsonObject
        {
            ["hook_type_primary"] = Enum(hooks),
            ["hook_types_secondary"] = new JsonObject { ["type"] = "array", ["items"] = Enum(hooks) },
            ["hook_text"] = NullableString(),
            ["hook_template"] = NullableString(),
            ["hook_modality"] = Enum(HookTaxonomy.Modalities),
            ["format"] = Enum(formats),
            ["shot_scale"] = NullableEnum(HookTaxonomy.ShotScales),
            ["pov"] = NullableEnum(HookTaxonomy.Povs),
            ["music_role"] = NullableEnum(HookTaxonomy.MusicRoles),
            ["emotion"] = NullableEnum(HookTaxonomy.Emotions),
            ["cta_type"] = Enum(HookTaxonomy.CtaTypes),
            ["product_category"] = NullableString(),
            ["on_screen_text"] = NullableString(),
            ["confidence"] = new JsonObject { ["type"] = "number" },
        };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray(props.Select(p => (JsonNode)p.Key).ToArray()),
            ["additionalProperties"] = false,
        };
    }

    /// <summary>
    /// Đọc JSON AI trả về (đúng khuôn trên) → HookResult. Phích nào cũng dùng hàm này → cùng cách đọc.
    /// Trường thiếu/sai kiểu → null (không ném lỗi): một trường lỗi không làm mất cả kết quả.
    /// </summary>
    public static HookResult ParseResult(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string? S(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        double? D(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        var secondary = r.TryGetProperty("hook_types_secondary", out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray()
            : [];
        return new HookResult(
            S("hook_type_primary"), secondary, S("hook_text"), S("hook_template"), S("hook_modality"), S("format"),
            S("shot_scale"), S("pov"), S("music_role"), S("emotion"), S("cta_type"), S("product_category"),
            S("on_screen_text"), D("confidence"), json);
    }
}
