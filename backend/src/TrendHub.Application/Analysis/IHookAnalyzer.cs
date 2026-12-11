using TrendHub.Domain;

namespace TrendHub.Application.Analysis;

/// <summary>1 khung hình JPEG trong 3 giây đầu.</summary>
public sealed record HookFrame(double AtSeconds, byte[] Jpeg);

/// <summary>
/// Mọi thứ AI cần biết về 1 video. Depth = Full: có khung hình + lời nói (top 10% đã tải MP4);
/// Metadata: chỉ caption/hashtag/nhạc (90% còn lại, rẻ hơn nhiều).
/// </summary>
public sealed record HookInput(
    string VideoId,
    AnalysisDepth Depth,
    string? Caption,
    IReadOnlyList<string> Hashtags,
    string? SoundTitle,
    bool? SoundIsOriginal,
    double? DurationS,
    /// <summary>Lời nói 0–5s (Whisper). Null = không có tiếng nói.</summary>
    string? Transcript,
    double? CutsPerSec,
    IReadOnlyList<HookFrame> Frames);

/// <summary>
/// Kết quả CHUẨN mà mọi AI phải trả về (đúng khuôn <see cref="HookPrompt.JsonSchema"/>).
/// Giá trị thô chưa chuẩn hóa: HookAnalyzeService gọi HookTaxonomy.Normalize* trước khi lưu.
/// </summary>
public sealed record HookResult(
    string? HookTypePrimary,
    IReadOnlyList<string> HookTypesSecondary,
    string? HookText,
    string? HookTemplate,
    string? HookModality,
    string? Format,
    string? ShotScale,
    string? Pov,
    string? MusicRole,
    string? Emotion,
    string? CtaType,
    string? ProductCategory,
    string? OnScreenText,
    double? Confidence,
    /// <summary>Nguyên văn JSON AI trả (lưu vào video_analysis.raw_json để soát lại).</summary>
    string RawJson,
    /// <summary>Token đã dùng và tiền đã tốn cho lần gọi này (phích miễn phí để 0).</summary>
    long InputTokens = 0,
    long OutputTokens = 0,
    decimal CostUsd = 0);

/// <summary>
/// "Ổ CẮM" cho AI phân loại hook. Mỗi nhà cung cấp (Claude, Gemini, model chạy máy...) là 1 "phích cắm"
/// = 1 class cài interface này. Phần còn lại (tải video, ffmpeg, Whisper, lưu DB, web) KHÔNG đổi khi đổi AI.
/// Chọn phích bằng cấu hình "Analysis:Analyzer". Chưa gắn gì → <see cref="IsReady"/> = false → job bỏ qua, không lỗi.
/// </summary>
public interface IHookAnalyzer
{
    /// <summary>Tên phích, vd "none", "claude", "gemini".</summary>
    string Name { get; }

    /// <summary>Model cụ thể, vd "claude-haiku-5-5" → lưu vào video_analysis.model.</summary>
    string Model { get; }

    /// <summary>Đã đủ cấu hình (có key...) để gọi chưa.</summary>
    bool IsReady { get; }

    /// <summary>Lý do chưa sẵn sàng (vd "thiếu key"), để hiện trên web. Null khi đã sẵn sàng.</summary>
    string? NotReadyReason { get; }

    /// <summary>Ước tính USD cho 1 video có khung hình (để hộp thoại xác nhận báo trước chi phí).</summary>
    decimal EstimatedUsdPerVideo { get; }

    /// <summary>Phân loại 1 video. Lỗi tạm thời (mạng, hết lượt) → ném exception; service đếm là Failed rồi đi tiếp.</summary>
    Task<HookResult> AnalyzeAsync(HookInput input, CancellationToken ct);
}
