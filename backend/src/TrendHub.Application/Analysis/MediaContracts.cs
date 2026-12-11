using TrendHub.Domain;

namespace TrendHub.Application.Analysis;

/// <summary>Kết quả cắt 1 file MP4 (ffmpeg). Đường dẫn là file tạm trong thư mục làm việc.</summary>
public sealed record ExtractedMedia(
    double? DurationS,
    /// <summary>Thời điểm (giây) các lần chuyển cảnh trong cả video.</summary>
    IReadOnlyList<double> CutTimes,
    /// <summary>Khung hình 0–3s theo thứ tự thời gian.</summary>
    IReadOnlyList<(double AtSeconds, string Path)> Frames,
    /// <summary>WAV 16 kHz mono của vài giây đầu; null khi video không có tiếng.</summary>
    string? WavPath);

/// <summary>Cắt video thành khung hình + âm thanh + đếm cắt cảnh. Tách interface để test không cần ffmpeg.</summary>
public interface IMediaExtractor
{
    Task<ExtractedMedia> ExtractAsync(string mp4Path, string workDir, CancellationToken ct);
}

public sealed record TranscriptSegment(double Start, double End, string Text);

/// <summary>Nghe file WAV → chữ (Whisper chạy trên máy). Tách interface để test không cần model 140 MB.</summary>
public interface ITranscriber
{
    Task<IReadOnlyList<TranscriptSegment>> TranscribeAsync(string wavPath, CancellationToken ct);
}

/// <summary>Các phép tính nhỏ trên kết quả cắt/nghe — hàm thuần, test dễ.</summary>
public static class MediaMath
{
    /// <summary>Nhịp cắt cảnh: dưới <paramref name="slowBelow"/> lần/giây = chậm, từ <paramref name="fastFrom"/> = nhanh.</summary>
    public static Pacing? ClassifyPacing(double? cutsPerSec, double slowBelow, double fastFrom) => cutsPerSec switch
    {
        null => null,
        < 0 => null,
        var c when c < slowBelow => Pacing.Slow,
        var c when c >= fastFrom => Pacing.Fast,
        _ => Pacing.Medium,
    };

    /// <summary>
    /// Chỉ giữ LỜI NÓI: bỏ [Music], (applause), chuỗi chỉ có dấu câu, và đoạn có ♪/♫ (Whisper đánh dấu lời HÁT).
    /// Chạy thật 11/12/2026: 34 video top → nhiều video lipsync ra "♪ ... ♪" — đó là lời bài nhạc, không phải câu hook
    /// creator nói. Nhận ra "nhép theo nhạc" là việc của AI (có tên bài nhạc + khung hình).
    /// </summary>
    public static IReadOnlyList<TranscriptSegment> CleanSegments(IEnumerable<TranscriptSegment> segments) =>
        segments.Select(s => s with { Text = s.Text.Trim() })
            .Where(s => s.Text.Length > 0
                        && !(s.Text.StartsWith('[') && s.Text.EndsWith(']'))
                        && !(s.Text.StartsWith('(') && s.Text.EndsWith(')'))
                        && !s.Text.Contains('♪') && !s.Text.Contains('♫')
                        && s.Text.Any(char.IsLetterOrDigit))
            .ToList();

    public static string? JoinText(IEnumerable<TranscriptSegment> segments) =>
        string.Join(' ', segments.Select(s => s.Text)) is { Length: > 0 } t ? t : null;

    /// <summary>Tỉ lệ thời gian có lời trong <paramref name="windowS"/> giây đầu (0–1).</summary>
    public static double SpeechRatio(IEnumerable<TranscriptSegment> segments, double windowS)
    {
        if (windowS <= 0) return 0;
        var spoken = segments.Sum(s => Math.Max(0, Math.Min(s.End, windowS) - Math.Max(0, s.Start)));
        return Math.Round(Math.Clamp(spoken / windowS, 0, 1), 3);
    }
}
