using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analysis;
using Whisper.net;
using Whisper.net.Ggml;

// Phích cắm ITranscriber (Bước 7a). Được MediaPrepareService gọi với file WAV 16 kHz mà FfmpegExtractor tách ra.
// Đăng ký singleton trong DependencyInjection.Ingestion → model chỉ nạp 1 lần cho cả Worker.
namespace TrendHub.Infrastructure.Analysis;

/// <summary>
/// Nghe WAV → chữ bằng Whisper (model base.en của OpenAI, mã nguồn mở) chạy NGAY TRÊN MÁY qua Whisper.net. Miễn phí.
/// Model (~140 MB) tải 1 lần về AnalysisOptions.WhisperModelPath. Nạp model tốn ~1s → giữ 1 factory cho cả app (singleton).
/// </summary>
public sealed class WhisperTranscriber(IOptions<AnalysisOptions> options, ILogger<WhisperTranscriber> log)
    : ITranscriber, IDisposable
{
    private readonly SemaphoreSlim _load = new(1, 1);
    private WhisperFactory? _factory;

    public async Task<IReadOnlyList<TranscriptSegment>> TranscribeAsync(string wavPath, CancellationToken ct)
    {
        var factory = await GetFactoryAsync(ct);
        // Processor KHÔNG dùng chung giữa các luồng → mỗi file 1 processor (rẻ, model đã nạp sẵn trong factory)
        await using var processor = factory.CreateBuilder().WithLanguage("en").Build();
        await using var wav = File.OpenRead(wavPath);
        var segments = new List<TranscriptSegment>();
        await foreach (var s in processor.ProcessAsync(wav, ct))
            segments.Add(new TranscriptSegment(s.Start.TotalSeconds, s.End.TotalSeconds, s.Text));
        return segments;
    }

    /// <summary>Nạp model đúng 1 lần dù nhiều luồng gọi cùng lúc (khóa SemaphoreSlim + kiểm tra 2 lần).</summary>
    private async Task<WhisperFactory> GetFactoryAsync(CancellationToken ct)
    {
        if (_factory is not null) return _factory;
        await _load.WaitAsync(ct);
        try
        {
            if (_factory is not null) return _factory;
            var path = options.Value.WhisperModelPath;
            if (!File.Exists(path))
            {
                log.LogInformation("Chưa có model Whisper → tải base.en (~140 MB, 1 lần) về {Path}", path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var tmp = path + ".part";   // tải vào file tạm rồi đổi tên: đứt mạng giữa chừng không để lại model hỏng
                await using (var model = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(GgmlType.BaseEn, cancellationToken: ct))
                await using (var file = File.Create(tmp))
                    await model.CopyToAsync(file, ct);
                File.Move(tmp, path, overwrite: true);
            }
            return _factory = WhisperFactory.FromPath(path);
        }
        finally
        {
            _load.Release();
        }
    }

    public void Dispose()
    {
        _factory?.Dispose();
        _load.Dispose();
    }
}
