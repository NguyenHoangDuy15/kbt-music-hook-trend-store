namespace TrendHub.Application.Analysis;

/// <summary>
/// Bộ nhãn hook/format DÙNG CHUNG cho mọi AI (Claude, Gemini, model chạy máy...) và cho người gắn nhãn tay.
/// Cùng một bộ nhãn → so được AI nào phân loại đúng hơn (xem HookAccuracy).
///
/// Đổi nhãn/định nghĩa → tăng <see cref="PromptVersion"/>: kết quả cũ vẫn giữ (khóa video + depth + version),
/// HookAnalyzeJob chạy lại theo version mới.
/// Định nghĩa viết tiếng Anh vì gửi thẳng cho AI (video là thị trường US).
/// </summary>
public static class HookTaxonomy
{
    public const string PromptVersion = "hook-v1";
    public const string Other = "other";

    public sealed record Label(string Slug, string Group, string Definition, string Vi);

    /// <summary>Kiểu hook (3 giây đầu). Group: spoken = lời nói, visual = hình ảnh, audio = âm thanh.</summary>
    public static readonly IReadOnlyList<Label> Hooks =
    [
        new("question", "spoken", "Opens with a direct question to the viewer.", "Câu hỏi"),
        new("bold_claim", "spoken", "Opens with a strong, surprising or controversial statement.", "Khẳng định gây sốc"),
        new("curiosity_gap", "spoken", "Teases information but withholds it so the viewer must keep watching.", "Gợi tò mò"),
        new("callout_stop_scroll", "spoken", "Calls out a specific audience or tells them to stop scrolling (\"If you have dry skin...\").", "Gọi thẳng người xem"),
        new("pov", "spoken", "\"POV:\" framing that puts the viewer inside a scenario.", "POV"),
        new("how_to_promise", "spoken", "Promises to teach how to do or get something.", "Hứa hướng dẫn"),
        new("list_number", "spoken", "Announces a numbered list (\"3 things...\", \"5 mistakes...\").", "Danh sách số"),
        new("storytime", "spoken", "Starts telling a personal story (\"So this happened...\").", "Kể chuyện"),
        new("result_first", "spoken", "Shows or states the final result before explaining how.", "Kết quả trước"),
        new("consequence_reveal", "spoken", "Reveals a consequence or stakes (\"This is why you should never...\").", "Hé lộ hậu quả"),
        new("myth_bust", "spoken", "Corrects a common belief (\"Stop doing X, it's wrong\").", "Đập tan hiểu lầm"),
        new("challenge_test", "spoken", "Sets up a challenge, test or experiment.", "Thử thách / thử nghiệm"),
        new("before_after", "visual", "Shows a before/after transformation.", "Trước / sau"),
        new("pattern_interrupt", "visual", "Unexpected visual action, motion or cut that breaks scrolling.", "Phá nhịp bằng hình"),
        new("product_reveal", "visual", "Reveals or unboxes a product in the opening frames.", "Khoe sản phẩm"),
        new("asmr_closeup", "visual", "Satisfying close-up visuals or sounds (ASMR, textures).", "Cận cảnh ASMR"),
        new("reaction_face", "visual", "Opens on an expressive face or reaction.", "Biểu cảm khuôn mặt"),
        new("text_overlay_only", "visual", "Hook is carried by on-screen text with no speech.", "Chỉ chữ trên màn hình"),
        new("trend_sound_lipsync", "audio", "Lip-syncs or acts to a trending sound.", "Nhép theo nhạc trend"),
        new("duet_stitch", "audio", "Hook comes from another creator's clip (duet or stitch).", "Duet / stitch"),
    ];

    /// <summary>Format (cách quay) của cả video.</summary>
    public static readonly IReadOnlyList<Label> Formats =
    [
        new("talking_head", "format", "Person talks to camera.", "Nói thẳng vào camera"),
        new("voiceover_broll", "format", "Voice-over on top of b-roll footage.", "Lồng tiếng trên cảnh phụ"),
        new("green_screen", "format", "Creator in front of an image/screenshot background.", "Green screen"),
        new("duet", "format", "Side-by-side duet with another video.", "Duet"),
        new("stitch", "format", "Starts with another creator's clip, then responds.", "Stitch"),
        new("slideshow", "format", "Sequence of still photos.", "Trình chiếu ảnh"),
        new("skit", "format", "Acted scene or sketch, often with characters.", "Tiểu phẩm"),
        new("asmr", "format", "ASMR / satisfying content.", "ASMR"),
        new("tutorial_demo", "format", "Step-by-step demonstration.", "Hướng dẫn / demo"),
        new("vlog", "format", "Day-in-the-life or vlog footage.", "Vlog"),
        new("screen_record", "format", "Screen recording of an app or website.", "Quay màn hình"),
        new("lipsync_dance", "format", "Lip-sync or dance to music.", "Nhép / nhảy theo nhạc"),
        new("interview_street", "format", "Street interview or Q&A with people.", "Phỏng vấn đường phố"),
    ];

    // Các trường phụ: danh sách ngắn, giá trị lạ → null (không đoán).
    public static readonly IReadOnlyList<string> Modalities = ["spoken", "visual", "audio", "text", "mixed"];
    public static readonly IReadOnlyList<string> ShotScales = ["closeup", "medium", "wide", "screen", "mixed"];
    public static readonly IReadOnlyList<string> Povs = ["first_person", "second_person", "third_person", "none"];
    public static readonly IReadOnlyList<string> MusicRoles = ["none", "background", "lipsync", "dance", "featured"];
    public static readonly IReadOnlyList<string> Emotions = ["funny", "inspiring", "shocking", "relatable", "satisfying", "informative", "emotional", "neutral"];
    public static readonly IReadOnlyList<string> CtaTypes = ["none", "follow", "comment", "like", "save", "share", "buy", "link_in_bio", "visit"];

    private static readonly HashSet<string> HookSlugs = Hooks.Select(h => h.Slug).ToHashSet();
    private static readonly HashSet<string> FormatSlugs = Formats.Select(f => f.Slug).ToHashSet();

    /// <summary>Chuẩn hóa "Bold Claim" / "bold-claim" → "bold_claim".</summary>
    public static string? Slugify(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
    }

    /// <summary>Nhãn hook hợp lệ, hoặc "other" khi AI trả nhãn ngoài danh sách; null khi trống.</summary>
    public static string? NormalizeHook(string? value) =>
        Slugify(value) is { } s ? HookSlugs.Contains(s) ? s : Other : null;

    public static string? NormalizeFormat(string? value) =>
        Slugify(value) is { } s ? FormatSlugs.Contains(s) ? s : Other : null;

    /// <summary>Trường phụ: ngoài danh sách → null.</summary>
    public static string? NormalizeOption(string? value, IReadOnlyList<string> allowed) =>
        Slugify(value) is { } s && allowed.Contains(s) ? s : null;

    public static bool IsHook(string? slug) => slug == Other || (slug is not null && HookSlugs.Contains(slug));
    public static bool IsFormat(string? slug) => slug == Other || (slug is not null && FormatSlugs.Contains(slug));
}
