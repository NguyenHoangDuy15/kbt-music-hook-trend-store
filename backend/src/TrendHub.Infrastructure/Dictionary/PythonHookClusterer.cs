using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Dictionary;

// Phích cắm IHookClusterer (Bước 8): cầu nối .NET ↔ Python. Gọi bởi DictionaryBuildService.ClusterAsync.
// Không đọc/ghi DB; kết quả (vector, tọa độ UMAP, số cụm) được DictionaryBuildService lưu vào analytics.hook_*.
namespace TrendHub.Infrastructure.Dictionary;

/// <summary>
/// Gọi analysis/cluster.py bằng uv: gửi câu hook qua stdin (JSON), nhận vector + tọa độ + cụm qua stdout (JSON).
/// Python không đụng DB, không cần key → an toàn và dễ thử tay:
///   uv run --project analysis python analysis/cluster.py &lt; input.json
/// Lần đầu uv tự tạo môi trường Python + tải model nhúng (~70 MB) → chậm hơn (~1 phút).
/// </summary>
public sealed class PythonHookClusterer(IOptions<DictionaryOptions> options, ILogger<PythonHookClusterer> log) : IHookClusterer
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    // Khuôn JSON trao đổi với cluster.py (snake_case: min_cluster_size, ...). Phải khớp với phần đọc/ghi trong cluster.py.
    private sealed record Request(IEnumerable<Item> Items, string Model, int MinClusterSize, int Seed);
    private sealed record Item(string Id, string Text);
    private sealed record Response(string Model, List<Point> Points, List<Cluster> Clusters);
    private sealed record Point(string Id, float[] Embedding, float X, float Y, int Cluster);
    private sealed record Cluster([property: JsonPropertyName("cluster")] int Id, int Size, string Medoid);

    public async Task<ClusterResult> ClusterAsync(IReadOnlyList<(string VideoId, string Text)> items, CancellationToken ct)
    {
        var o = options.Value;
        var dir = FindAnalysisDir(o.AnalysisDir);
        var psi = new ProcessStartInfo(ResolveUv(o.UvPath))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = dir,
        };
        // = uv run --quiet --project analysis python analysis/cluster.py (ArgumentList tự xử lý dấu cách trong đường dẫn)
        foreach (var a in new[] { "run", "--quiet", "--project", dir, "python", Path.Combine(dir, "cluster.py") }) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được uv.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(o.ClusterTimeoutSeconds));
        // Đọc stdout/stderr SONG SONG với việc ghi stdin: nếu chờ ghi xong mới đọc, bộ đệm ống đầy → 2 bên chờ nhau mãi
        var stdout = p.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = p.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await JsonSerializer.SerializeAsync(p.StandardInput.BaseStream,
                new Request(items.Select(i => new Item(i.VideoId, i.Text)), o.EmbedModel, o.MinClusterSize, 42), Json, timeout.Token);   // seed 42: UMAP ra cùng bản đồ mỗi lần chạy
            p.StandardInput.Close();   // đóng stdin = báo Python "hết dữ liệu" → nó mới bắt đầu tính
            await p.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException($"cluster.py chạy quá {o.ClusterTimeoutSeconds}s.");
        }

        var err = (await stderr).Trim();
        if (err.Length > 0) log.LogInformation("cluster.py: {Stderr}", err.Length > 1000 ? err[..1000] : err);
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"cluster.py lỗi (mã {p.ExitCode}): {Last(err)}");

        var r = JsonSerializer.Deserialize<Response>(await stdout, Json) ?? throw new InvalidOperationException("cluster.py không trả JSON.");
        return new ClusterResult(r.Model,
            r.Points.Select(x => new ClusterPoint(x.Id, x.Embedding, x.X, x.Y, x.Cluster)).ToList(),
            r.Clusters.Select(c => new ClusterInfo(c.Id, c.Size, c.Medoid)).ToList());
    }

    private static string Last(string s)
    {
        var lines = s.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return lines.Length == 0 ? "(không có lời nhắn)" : lines[^1];
    }

    /// <summary>uv trên PATH; Worker mở từ chỗ khác (PATH thiếu ~/.local/bin) → thử đường dẫn cài mặc định.</summary>
    private static string ResolveUv(string configured)
    {
        if (Path.IsPathRooted(configured)) return configured;
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        if (path.Any(d => File.Exists(Path.Combine(d, configured)))) return configured;
        var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "uv");
        return File.Exists(home) ? home : configured;
    }

    /// <summary>Tìm thư mục "analysis" chứa cluster.py: cấu hình → đi lên từ thư mục chạy và thư mục hiện tại.</summary>
    public static string FindAnalysisDir(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
            return File.Exists(Path.Combine(configured, "cluster.py"))
                ? Path.GetFullPath(configured)
                : throw new DirectoryNotFoundException($"Dictionary:AnalysisDir = {configured} không có cluster.py.");
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            for (var d = new DirectoryInfo(start); d is not null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "analysis", "cluster.py")))
                    return Path.Combine(d.FullName, "analysis");
        throw new DirectoryNotFoundException("Không tìm thấy analysis/cluster.py (đặt Dictionary:AnalysisDir).");
    }
}
