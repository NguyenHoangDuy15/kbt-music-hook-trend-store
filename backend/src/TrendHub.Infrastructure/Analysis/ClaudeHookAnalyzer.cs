using System.Text.Json;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analysis;
using TrendHub.Domain;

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
///   - Gọi qua ClaudeJsonCaller: mỗi lần gọi tự ghi sổ chi phí (raw.llm_call) + trả số token/tiền để job cộng tổng.
/// Đổi key trong user-secrets cần khởi động lại Api/Worker (đã thử: app không tự nạp lại).
/// </summary>
public sealed class ClaudeHookAnalyzer(IOptionsMonitor<ClaudeOptions> options, ClaudeJsonCaller caller) : IHookAnalyzer
{
    private static readonly Dictionary<string, JsonElement> Schema =
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(HookPrompt.JsonSchema)!;

    private ClaudeOptions Opt => options.CurrentValue;

    public string Name => "claude";
    public string Model => Opt.Model;
    public bool IsReady => caller.HasKey;
    public string? NotReadyReason => IsReady ? null : "thiếu Anthropic:ApiKey trong user-secrets";
    public decimal EstimatedUsdPerVideo => Opt.EstimatedUsdPerVideo;

    public async Task<HookResult> AnalyzeAsync(HookInput input, CancellationToken ct)
    {
        var o = Opt;
        var content = new List<ContentBlockParam>();
        foreach (var f in input.Frames)   // ảnh trước, chữ sau: Claude đọc ảnh tốt hơn khi câu hỏi nằm cuối
            content.Add(new ImageBlockParam
            {
                Source = new Base64ImageSource { Data = Convert.ToBase64String(f.Jpeg), MediaType = MediaType.ImageJpeg },
            });
        content.Add(new TextBlockParam { Text = HookPrompt.BuildUserText(input) });

        var purpose = input.Depth == AnalysisDepth.Full ? "hook-full" : "hook-metadata";
        var reply = await caller.CallAsync(new ClaudeJsonRequest(
            purpose, input.VideoId, o.Model, o.Effort, o.MaxTokens,
            new ClaudePrice(o.InputUsdPerMTok, o.OutputUsdPerMTok), HookPrompt.System, content, Schema), ct);

        return HookPrompt.ParseResult(reply.Json) with
        {
            InputTokens = reply.InputTokens,
            OutputTokens = reply.OutputTokens,
            CostUsd = reply.CostUsd,
        };
    }
}
