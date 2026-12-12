using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrendHub.Application.Analysis;

// Cửa DUY NHẤT gọi Claude API trong hệ thống (SDK chính thức Anthropic).
// Dùng bởi: ClaudeHookAnalyzer (Haiku, phân loại hook) và ClaudeDictionaryWriter (Sonnet, viết từ điển).
// Ghi: raw.llm_call qua ILlmUsageLog (mỗi lần gọi 1 dòng). Đọc sổ: GET /api/llm/usage.
namespace TrendHub.Infrastructure.Analysis;

/// <summary>Bảng giá của 1 model (USD / 1 triệu token). CacheRead null = 10% giá vào (đa số model).</summary>
public sealed record ClaudePrice(decimal InputUsdPerMTok, decimal OutputUsdPerMTok, decimal? CacheReadUsdPerMTok = null)
{
    /// <summary>Tiền 1 lần gọi: token vào thường + ghi cache (×1,25) + đọc cache + token ra.</summary>
    public decimal Cost(long input, long output, long cacheWrite, long cacheRead) =>
        (input + cacheWrite * 1.25m) * InputUsdPerMTok / 1_000_000m
        + cacheRead * (CacheReadUsdPerMTok ?? InputUsdPerMTok * 0.1m) / 1_000_000m
        + output * OutputUsdPerMTok / 1_000_000m;
}

/// <summary>Đề bài 1 lần gọi: model, lời dặn (system, có cache), nội dung, khuôn JSON phải trả.</summary>
public sealed record ClaudeJsonRequest(
    string Purpose, string? Ref, string Model, string Effort, int MaxTokens, ClaudePrice Price,
    string System, IReadOnlyList<ContentBlockParam> Content, Dictionary<string, JsonElement> Schema);

public sealed record ClaudeJsonReply(string Json, long InputTokens, long OutputTokens, decimal CostUsd);

/// <summary>
/// Gọi Claude và nhận JSON đúng khuôn (structured outputs). Dùng chung cho phân loại hook (Bước 7) và viết từ điển (Bước 8).
/// MỖI lần gọi ghi 1 dòng vào sổ chi phí (ILlmUsageLog), kể cả khi lỗi → luôn biết đã tiêu bao nhiêu.
/// Key lấy từ Anthropic:ApiKey (user-secrets / biến môi trường), không bao giờ ghi ra log.
/// </summary>
public sealed class ClaudeJsonCaller(IOptionsMonitor<ClaudeOptions> options, ILlmUsageLog usage, ILogger<ClaudeJsonCaller> log)
{
    private readonly Lock _gate = new();
    private (string Key, AnthropicClient Client)? _cached;

    public bool HasKey => !string.IsNullOrWhiteSpace(options.CurrentValue.ApiKey);

    /// <summary>1 client cho mỗi key (giữ kết nối HTTP); key đổi → tạo client mới.</summary>
    private AnthropicClient Client()
    {
        var key = options.CurrentValue.ApiKey?.Trim();
        if (string.IsNullOrEmpty(key)) throw new InvalidOperationException("Chưa có Anthropic:ApiKey.");
        lock (_gate)
        {
            if (_cached is not { } c || c.Key != key) _cached = (key, new AnthropicClient { ApiKey = key });
            return _cached.Value.Client;
        }
    }

    public async Task<ClaudeJsonReply> CallAsync(ClaudeJsonRequest r, CancellationToken ct)
    {
        var client = Client();
        var request = new MessageCreateParams
        {
            Model = r.Model,
            MaxTokens = r.MaxTokens,
            // Lời dặn giống hệt nhau giữa các lần gọi → đánh dấu cache (đủ dài thì lần sau rẻ hơn)
            System = new List<TextBlockParam> { new() { Text = r.System, CacheControl = new CacheControlEphemeral() } },
            Messages = [new UserMessageParam { Content = r.Content.ToList() }],
            OutputConfig = new OutputConfig { Effort = ParseEffort(r.Effort), Format = new JsonOutputFormat { Schema = r.Schema } },
        };

        Message response;
        try
        {
            response = await client.Messages.Create(request, ct);
        }
        catch (Anthropic.Exceptions.AnthropicApiException e)
        {
            // Lỗi từ API (key sai, sai khuôn, hết tiền...): Anthropic không tính tiền → ghi sổ với $0 + lý do.
            var error = $"Claude API {(int)e.StatusCode}: {Trim(e.ResponseBody)}";
            await RecordAsync(new LlmCallRecord(r.Purpose, r.Model, r.Ref, 0, 0, 0, 0, 0, false, error), ct);
            throw new InvalidOperationException(error, e);
        }

        // usage: InputTokens = token vào KHÔNG qua cache; cache ghi/đọc tính giá riêng (xem ClaudePrice.Cost)
        var u = response.Usage;
        long cacheWrite = u.CacheCreationInputTokens ?? 0, cacheRead = u.CacheReadInputTokens ?? 0;
        var cost = r.Price.Cost(u.InputTokens, u.OutputTokens, cacheWrite, cacheRead);
        log.LogInformation("Claude {Purpose} {Ref}: vào {In} (+cache ghi {CW}, đọc {CR}), ra {Out} token, ${Cost:0.00000}",
            r.Purpose, r.Ref, u.InputTokens, cacheWrite, cacheRead, u.OutputTokens, cost);

        // Đã gọi là đã tính tiền → dừng bất thường vẫn ghi sổ đủ tiền, rồi mới báo lỗi.
        var stop = response.StopReason == "refusal" ? "refusal" : response.StopReason == "max_tokens" ? "max_tokens" : null;
        // Structured outputs: nội dung trả về là các khối text ghép lại thành đúng 1 JSON theo Schema
        var json = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));
        var error2 = stop is not null ? $"Claude dừng vì {stop} (không có kết quả, tốn ${cost:0.00000})."
            : string.IsNullOrWhiteSpace(json) ? "Claude không trả về JSON." : null;
        await RecordAsync(new LlmCallRecord(r.Purpose, r.Model, r.Ref, u.InputTokens, u.OutputTokens, cacheWrite, cacheRead,
            cost, error2 is null, error2), ct);
        if (error2 is not null) throw new InvalidOperationException(error2);

        return new ClaudeJsonReply(json, u.InputTokens + cacheWrite + cacheRead, u.OutputTokens, cost);
    }

    /// <summary>Sổ lỗi không được làm hỏng kết quả AI đã trả tiền → chỉ ghi log cảnh báo.</summary>
    private async Task RecordAsync(LlmCallRecord call, CancellationToken ct)
    {
        try { await usage.RecordAsync(call, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Không ghi được sổ chi phí AI ({Purpose} {Ref}, ${Cost})", call.Purpose, call.Ref, call.CostUsd);
        }
    }

    private static string Trim(string? body) =>
        string.IsNullOrWhiteSpace(body) ? "(không có nội dung)" : body.Length > 400 ? body[..400] + "…" : body;

    /// <summary>Chuỗi cấu hình → mức effort của API; giá trị lạ → low (rẻ nhất).</summary>
    private static Effort ParseEffort(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "medium" => Effort.Medium,
        "high" => Effort.High,
        _ => Effort.Low,
    };
}
