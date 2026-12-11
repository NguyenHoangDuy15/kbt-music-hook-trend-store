using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analysis;

namespace TrendHub.Infrastructure.Analysis;

/// <summary>
/// Gọi thẳng ffmpeg/ffprobe (cài bằng brew install ffmpeg) qua Process — không cần thư viện bọc.
/// 3 việc, đều miễn phí và chạy trên máy:
///   1. ffprobe: độ dài + có âm thanh không.
///   2. Đếm cắt cảnh cả video: filter "select='gt(scene,ngưỡng)'" + showinfo in thời điểm từng cảnh mới.
///   3. FrameCount khung hình đều nhau trong FrameSeconds giây đầu + WAV 16 kHz mono của AudioSeconds giây đầu (cho Whisper).
/// Tham số truyền bằng ArgumentList (không qua shell) → tên file lạ không phá được lệnh.
/// </summary>
public sealed partial class FfmpegExtractor(IOptions<AnalysisOptions> options) : IMediaExtractor
{
    /// <summary>Đổi cách cắt (số khung, ngưỡng...) → tăng version → MediaPrepareJob làm lại.</summary>
    /// v2 (11/12/2026): bỏ lời hát ♪ khỏi transcript.
    public const string Version = "ff-v2";

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    [GeneratedRegex(@"pts_time:(\d+(?:\.\d+)?)")]
    private static partial Regex PtsTime();

    public async Task<ExtractedMedia> ExtractAsync(string mp4Path, string workDir, CancellationToken ct)
    {
        var o = options.Value;
        var inv = CultureInfo.InvariantCulture;
        Directory.CreateDirectory(workDir);

        // 1. Độ dài + các luồng (video/audio)
        var probe = await RunAsync(o.FfprobePath, ["-v", "error", "-show_entries", "format=duration:stream=codec_type",
            "-of", "json", mp4Path], ct);
        double? duration = null;
        var hasAudio = false;
        using (var doc = JsonDocument.Parse(probe.Stdout))
        {
            if (doc.RootElement.TryGetProperty("format", out var f) && f.TryGetProperty("duration", out var d)
                && double.TryParse(d.GetString(), NumberStyles.Float, inv, out var dv))
                duration = dv;
            if (doc.RootElement.TryGetProperty("streams", out var streams))
                hasAudio = streams.EnumerateArray().Any(s => s.TryGetProperty("codec_type", out var t) && t.GetString() == "audio");
        }

        // 2. Cắt cảnh: thu nhỏ còn rộng 160px trước khi so (nhanh hơn nhiều, kết quả gần như nhau)
        var scene = await RunAsync(o.FfmpegPath, ["-hide_banner", "-nostats", "-i", mp4Path, "-an",
            "-vf", $"scale=160:-2,select='gt(scene\\,{o.SceneThreshold.ToString(inv)})',showinfo", "-f", "null", "-"], ct);
        var cuts = PtsTime().Matches(scene.Stderr)
            .Select(m => double.Parse(m.Groups[1].Value, inv)).Order().ToList();

        // 3a. Khung hình: fps = số khung / số giây → khung k ở giây k·(FrameSeconds/FrameCount)
        var fps = (o.FrameCount / o.FrameSeconds).ToString("0.####", inv);
        var pattern = Path.Combine(workDir, "f%02d.jpg");
        await RunAsync(o.FfmpegPath, ["-v", "error", "-y", "-i", mp4Path, "-t", o.FrameSeconds.ToString(inv), "-an",
            "-vf", $"fps={fps},scale={o.FrameWidth}:{o.FrameHeight}:force_original_aspect_ratio=decrease",
            "-frames:v", o.FrameCount.ToString(inv), "-q:v", "3", pattern], ct);
        var step = o.FrameSeconds / o.FrameCount;
        var frames = Enumerable.Range(1, o.FrameCount)
            .Select(i => (AtSeconds: Math.Round((i - 1) * step, 2), Path: Path.Combine(workDir, $"f{i:00}.jpg")))
            .Where(x => File.Exists(x.Path)).ToList();

        // 3b. Âm thanh 16 kHz mono (định dạng Whisper cần). Không có luồng audio → bỏ qua.
        string? wav = null;
        if (hasAudio)
        {
            wav = Path.Combine(workDir, "audio.wav");
            await RunAsync(o.FfmpegPath, ["-v", "error", "-y", "-i", mp4Path, "-t", o.AudioSeconds.ToString(inv), "-vn",
                "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", wav], ct);
            if (!File.Exists(wav)) wav = null;
        }

        return new ExtractedMedia(duration, cuts, frames, wav);
    }

    private sealed record ProcessResult(string Stdout, string Stderr);

    private static async Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Không chạy được {file}. Đã cài ffmpeg chưa? (brew install ffmpeg)");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        // Đọc stdout + stderr song song: đọc lần lượt có thể kẹt khi bộ đệm của 1 luồng đầy
        var stdout = p.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = p.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await p.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);
            throw;
        }
        var result = new ProcessResult(await stdout, await stderr);
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(file)} lỗi (mã {p.ExitCode}): {Tail(result.Stderr)}");
        return result;
    }

    private static string Tail(string s) => s.Length <= 400 ? s.Trim() : s[^400..].Trim();
}
