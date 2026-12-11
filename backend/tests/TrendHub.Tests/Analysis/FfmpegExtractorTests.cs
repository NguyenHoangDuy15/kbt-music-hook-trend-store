using System.Diagnostics;
using Microsoft.Extensions.Options;
using TrendHub.Infrastructure.Analysis;

namespace TrendHub.Tests.Analysis;

/// <summary>
/// Chạy ffmpeg THẬT trên clip tự dựng: 4 cảnh × 1 giây (đỏ, xanh dương, xanh lá, ảnh test) + tiếng bíp.
/// → phải thấy 3 lần cắt, 6 khung hình, 1 file WAV. Máy không có ffmpeg → bỏ qua (không fail).
/// </summary>
public sealed class FfmpegExtractorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "trendhub-fftest-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }   // gồm cả DirectoryNotFoundException
    }

    private static bool HasFfmpeg()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("ffmpeg", "-version") { RedirectStandardOutput = true, UseShellExecute = false });
            p!.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private async Task<string> MakeClipAsync(bool withAudio)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, withAudio ? "clip.mp4" : "silent.mp4");
        var args = new List<string> { "-v", "error", "-y" };
        foreach (var src in new[] { "color=c=red", "color=c=blue", "color=c=green", "testsrc2" })
            args.AddRange(["-f", "lavfi", "-i", $"{src}{(src.Contains('=') ? ':' : '=')}s=360x640:d=1:r=30"]);
        if (withAudio) args.AddRange(["-f", "lavfi", "-i", "sine=frequency=440:duration=4"]);
        args.AddRange(["-filter_complex", "[0][1][2][3]concat=n=4:v=1:a=0[v]", "-map", "[v]"]);
        if (withAudio) args.AddRange(["-map", "4", "-c:a", "aac"]);
        args.AddRange(["-c:v", "libx264", "-pix_fmt", "yuv420p", path]);
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
        return path;
    }

    private static FfmpegExtractor NewExtractor() => new(Options.Create(new AnalysisOptions()));

    [Fact]
    public async Task Extracts_cuts_frames_and_audio()
    {
        if (!HasFfmpeg()) return;
        var clip = await MakeClipAsync(withAudio: true);

        var r = await NewExtractor().ExtractAsync(clip, Path.Combine(_dir, "work"), CancellationToken.None);

        Assert.InRange(r.DurationS!.Value, 3.9, 4.2);
        Assert.Equal(3, r.CutTimes.Count);                                     // đổi cảnh ở giây 1, 2, 3
        Assert.All(r.CutTimes.Zip([1.0, 2.0, 3.0]), x => Assert.InRange(x.First, x.Second - 0.1, x.Second + 0.1));
        Assert.Equal([0, 0.5, 1, 1.5, 2, 2.5], r.Frames.Select(f => f.AtSeconds));
        Assert.All(r.Frames, f => Assert.True(new FileInfo(f.Path).Length > 0));
        Assert.NotNull(r.WavPath);
        Assert.True(new FileInfo(r.WavPath).Length > 100_000);                  // ~4s × 16 kHz × 2 byte
    }

    [Fact]
    public async Task Silent_video_has_no_wav()
    {
        if (!HasFfmpeg()) return;
        var clip = await MakeClipAsync(withAudio: false);
        var r = await NewExtractor().ExtractAsync(clip, Path.Combine(_dir, "work2"), CancellationToken.None);
        Assert.Null(r.WavPath);
        Assert.Equal(6, r.Frames.Count);
    }
}
