using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analysis;

namespace TrendHub.Infrastructure.Analysis;

/// <summary>Cấu hình phích "claude" (section "Anthropic"). Key nằm trong user-secrets / biến môi trường, không trong appsettings.</summary>
public sealed class ClaudeOptions
{
    public const string Section = "Anthropic";

    /// <summary>Claude API key. Đặt bằng: dotnet user-secrets set "Anthropic:ApiKey" ... (hoặc biến môi trường Anthropic__ApiKey).</summary>
    public string? ApiKey { get; set; }
    /// <summary>Haiku 5.5: rẻ nhất, hợp việc phân loại số lượng lớn. Đổi sang claude-sonnet-5-5 nếu cần chính xác hơn (đắt ~20 lần).</summary>
    public string Model { get; set; } = "claude-haiku-5-5";
    /// <summary>Mức suy nghĩ: low | medium | high. Phân loại → low là đủ, ít token hơn.</summary>
    public string Effort { get; set; } = "low";
    /// <summary>Trần token trả lời (gồm cả phần suy nghĩ). Kết quả JSON chỉ ~300 token.</summary>
    public int MaxTokens { get; set; } = 4096;
    /// <summary>Giá USD / 1 triệu token (Haiku 5.5, prompt ≤ 100K token). Đổi model thì đổi giá theo bảng giá Anthropic.</summary>
    public decimal InputUsdPerMTok { get; set; } = 0.10m;
    public decimal OutputUsdPerMTok { get; set; } = 0.50m;
    /// <summary>Ước tính 1 video (6 khung hình + chữ) để hộp thoại xác nhận báo trước; số thật ghi trong kết quả job.</summary>
    public decimal EstimatedUsdPerVideo { get; set; } = 0.002m;
}

/// <summary>
/// Phích cắm "claude": gửi 6 khung hình + lời nói + caption cho Claude, nhận JSON đúng khuôn HookPrompt.JsonSchema.
///   - System prompt (bộ nhãn + định nghĩa) giống hệt mọi video → đánh dấu cache để các lần sau rẻ hơn.
///   - Structured outputs (output_config.format): API buộc câu trả lời đúng khuôn → không phải đoán/cắt JSON.
///   - Mỗi lần gọi trả kèm số token + tiền để job cộng tổng.
/// </summary>
public sealed class ClaudeHookAnalyzer : IHookAnalyzer
{
    private readonly IOptionsMonitor<ClaudeOptions> _options;
    private readonly ILogger<ClaudeHookAnalyzer> _log;
    private readonly Lock _gate = new();
    private (string Key, AnthropicClient Client)? _cached;
    private static readonly Dictionary<string, JsonElement> Schema =
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(HookPrompt.JsonSchema)!;

    /// <summary>IOptionsMonitor: đọc cấu hình mới nhất mỗi lần gọi. Lưu ý: đổi key trong user-secrets vẫn cần khởi động lại Api/Worker (đã thử: app không tự nạp lại).</summary>
    public ClaudeHookAnalyzer(IOptionsMonitor<ClaudeOptions> options, ILogger<ClaudeHookAnalyzer> log)
    {
        _options = options;
        _log = log;
    }

    private ClaudeOptions Opt => _options.CurrentValue;

    /// <summary>1 client cho mỗi key (giữ kết nối HTTP); key đổi → tạo client mới.</summary>
    private AnthropicClient? Client()
    {
        var key = Opt.ApiKey?.Trim();
        if (string.IsNullOrEmpty(key)) return null;
        lock (_gate)
        {
            if (_cached is not { } c || c.Key != key) _cached = (key, new AnthropicClient { ApiKey = key });
            return _cached.Value.Client;
        }
    }

    public string Name => "claude";
    public string Model => Opt.Model;
    public bool IsReady => !string.IsNullOrWhiteSpace(Opt.ApiKey);
    public string? NotReadyReason => IsReady ? null : "thiếu Anthropic:ApiKey trong user-secrets";
    public decimal EstimatedUsdPerVideo => Opt.EstimatedUsdPerVideo;

    public async Task<HookResult> AnalyzeAsync(HookInput input, CancellationToken ct)
    {
        var o = Opt;
        var client = Client() ?? throw new InvalidOperationException("Chưa có Anthropic:ApiKey.");

        var content = new List<ContentBlockParam>();
        foreach (var f in input.Frames)   // ảnh trước, chữ sau: Claude đọc ảnh tốt hơn khi câu hỏi nằm cuối
            content.Add(new ImageBlockParam
            {
                Source = new Base64ImageSource { Data = Convert.ToBase64String(f.Jpeg), MediaType = MediaType.ImageJpeg },
            });
        content.Add(new TextBlockParam { Text = HookPrompt.BuildUserText(input) });

        Message response;
        try
        {
            response = await client.Messages.Create(BuildRequest(o, content), ct);
        }
        catch (Anthropic.Exceptions.AnthropicApiException e)
        {
            // Lỗi từ API (key sai, yêu cầu sai khuôn, hết tiền...) → ghi rõ mã + lời giải thích của Anthropic (không chứa key).
            throw new InvalidOperationException($"Claude API {(int)e.StatusCode}: {Trim(e.ResponseBody)}", e);
        }
        return ReadResponse(o, input.VideoId, response);
    }

    private static MessageCreateParams BuildRequest(ClaudeOptions o, List<ContentBlockParam> content) =>
        new()
        {
            Model = o.Model,
            MaxTokens = o.MaxTokens,
            System = new List<TextBlockParam> { new() { Text = HookPrompt.System, CacheControl = new CacheControlEphemeral() } },
            Messages = [new UserMessageParam { Content = content }],
            OutputConfig = new OutputConfig { Effort = ParseEffort(o.Effort), Format = new JsonOutputFormat { Schema = Schema } },
        };

    private static string Trim(string? body) =>
        string.IsNullOrWhiteSpace(body) ? "(không có nội dung)" : body.Length > 400 ? body[..400] + "…" : body;

    private HookResult ReadResponse(ClaudeOptions o, string videoId, Message response)
    {
        var u = response.Usage;
        long cacheWrite = u.CacheCreationInputTokens ?? 0, cacheRead = u.CacheReadInputTokens ?? 0;
        var cost = (u.InputTokens + cacheWrite * 1.25m + cacheRead * 0.1m) * o.InputUsdPerMTok / 1_000_000m
                   + u.OutputTokens * o.OutputUsdPerMTok / 1_000_000m;
        _log.LogInformation("Claude {VideoId}: vào {In} (+cache ghi {CW}, đọc {CR}), ra {Out} token, ${Cost:0.00000}",
            videoId, u.InputTokens, cacheWrite, cacheRead, u.OutputTokens, cost);

        // Đã gọi là đã tính tiền → báo lỗi kèm số tiền qua thông điệp (job đếm là Failed).
        var stop = response.StopReason == "refusal" ? "refusal" : response.StopReason == "max_tokens" ? "max_tokens" : null;
        if (stop is not null)
            throw new InvalidOperationException($"Claude dừng vì {stop} (không có kết quả, tốn ${cost:0.00000}).");

        var json = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("Claude không trả về JSON.");

        return HookPrompt.ParseResult(json) with
        {
            InputTokens = u.InputTokens + cacheWrite + cacheRead,
            OutputTokens = u.OutputTokens,
            CostUsd = cost,
        };
    }

    private static Effort ParseEffort(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "medium" => Effort.Medium,
        "high" => Effort.High,
        _ => Effort.Low,
    };
}
