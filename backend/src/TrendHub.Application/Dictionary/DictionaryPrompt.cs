using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrendHub.Application.Dictionary;

/// <summary>
/// Lời dặn + khuôn JSON cho AI viết 1 mục từ điển. Dùng chung cho mọi AI (như HookPrompt ở Bước 7).
/// Đổi lời dặn → tăng <see cref="Version"/>: mục cũ bị coi là "ví dụ đã đổi" và được viết lại ở lần dựng sau.
/// </summary>
public static class DictionaryPrompt
{
    public const string Version = "dict-v1";

    public const string System = """
        You write entries for a style dictionary used by a Vietnamese team that makes short videos for the TikTok US market.
        Each entry describes one hook type, video format or editing pace, based ONLY on the real example videos given.

        Rules:
        - Write name_vi, definition_vi, do and dont in Vietnamese (short, practical, no marketing fluff).
        - definition_vi: 1-2 sentences: what it is and why it stops the scroll, grounded in the examples.
        - template: ONE fill-in-the-blank opening line in ENGLISH (the videos target US viewers), with slots in square
          brackets, e.g. "POV: you just [situation] and [unexpected result]". Derive it from the examples' hook templates.
          Use null if the entry is about pacing or a format where an opening line makes no sense.
        - do: exactly 3 concrete tips. dont: exactly 3 concrete mistakes to avoid. Each item under 20 words.
        - Never copy a creator's name, handle or exact caption; generalise.
        """;

    public static string BuildUserText(EntryBrief b)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"Entry kind: {b.Kind.ToString().ToLowerInvariant()}");
        sb.AppendLine($"Label: {b.Label} (Vietnamese label: {b.LabelVi})");
        sb.AppendLine($"Label definition: {b.Definition}");
        var share = b.TotalVideos > 0 ? 100.0 * b.VideoCount / b.TotalVideos : 0;
        sb.AppendLine($"Videos with this label this period: {b.VideoCount} of {b.TotalVideos} analysed ({share.ToString("0", inv)}%).");
        sb.AppendLine();
        sb.AppendLine("Example videos (most viewed first):");
        var n = 0;
        foreach (var e in b.Examples)
        {
            n++;
            sb.Append($"{n}. plays={e.Plays.ToString("N0", inv)}");
            if (e.HookType is { } h) sb.Append($" | hook={h}");
            if (e.Format is { } f) sb.Append($" | format={f}");
            if (e.Pacing is { } p) sb.Append($" | pace={p}");
            if (e.Emotion is { } em) sb.Append($" | emotion={em}");
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(e.HookText)) sb.AppendLine($"   hook line: {Clip(e.HookText, 200)}");
            if (!string.IsNullOrWhiteSpace(e.HookTemplate)) sb.AppendLine($"   hook template: {Clip(e.HookTemplate, 200)}");
            if (!string.IsNullOrWhiteSpace(e.OnScreenText)) sb.AppendLine($"   on-screen text: {Clip(e.OnScreenText, 200)}");
            if (!string.IsNullOrWhiteSpace(e.Caption)) sb.AppendLine($"   caption: {Clip(e.Caption, 160)}");
        }
        return sb.ToString();
    }

    private static string Clip(string s, int max)
    {
        s = s.ReplaceLineEndings(" ").Trim();
        return s.Length > max ? s[..max] + "…" : s;
    }

    public static string JsonSchema { get; } = BuildSchema().ToJsonString();

    private static JsonObject BuildSchema()
    {
        static JsonObject Str() => new() { ["type"] = "string" };
        static JsonObject List() => new() { ["type"] = "array", ["items"] = Str() };
        var props = new JsonObject
        {
            ["name_vi"] = Str(),
            ["definition_vi"] = Str(),
            ["template"] = new JsonObject { ["anyOf"] = new JsonArray(Str(), new JsonObject { ["type"] = "null" }) },
            ["do"] = List(),
            ["dont"] = List(),
        };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray(props.Select(p => (JsonNode)p.Key).ToArray()),
            ["additionalProperties"] = false,
        };
    }

    /// <summary>Đọc JSON AI trả → EntryText. Thiếu trường → chuỗi rỗng / mảng rỗng (không ném lỗi).</summary>
    public static EntryText ParseResult(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string? S(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
        string[] L(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim())
                .Where(x => x.Length > 0).Take(5).ToArray()
            : [];
        return new EntryText(S("name_vi") ?? "", S("definition_vi") ?? "", string.IsNullOrWhiteSpace(S("template")) ? null : S("template"),
            L("do"), L("dont"));
    }
}
