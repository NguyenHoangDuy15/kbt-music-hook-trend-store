using System.Text.Json;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;
using TrendHub.Application.Dictionary;
using TrendHub.Infrastructure.Analysis;

namespace TrendHub.Infrastructure.Dictionary;

/// <summary>
/// Phích "claude" viết 1 mục từ điển từ ~10 video ví dụ (chỉ chữ: câu hook, khuôn câu, chữ trên màn hình, caption).
/// Gọi qua ClaudeJsonCaller → tự ghi sổ chi phí với purpose = "dictionary", ref = slug.
/// </summary>
public sealed class ClaudeDictionaryWriter(IOptionsMonitor<DictionaryOptions> options, ClaudeJsonCaller caller) : IDictionaryWriter
{
    private static readonly Dictionary<string, JsonElement> Schema =
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(DictionaryPrompt.JsonSchema)!;

    private DictionaryOptions Opt => options.CurrentValue;

    public string Name => "claude";
    public string Model => Opt.Model;
    public bool IsReady => caller.HasKey;
    public string? NotReadyReason => IsReady ? null : "thiếu Anthropic:ApiKey trong user-secrets";
    public decimal EstimatedUsdPerEntry => Opt.EstimatedUsdPerEntry;

    public async Task<EntryText> WriteAsync(EntryBrief brief, CancellationToken ct)
    {
        var o = Opt;
        var reply = await caller.CallAsync(new ClaudeJsonRequest(
            "dictionary", brief.Slug, o.Model, o.Effort, o.MaxTokens,
            new ClaudePrice(o.InputUsdPerMTok, o.OutputUsdPerMTok, o.CacheReadUsdPerMTok),
            DictionaryPrompt.System, [new TextBlockParam { Text = DictionaryPrompt.BuildUserText(brief) }], Schema), ct);
        return DictionaryPrompt.ParseResult(reply.Json) with
        {
            InputTokens = reply.InputTokens,
            OutputTokens = reply.OutputTokens,
            CostUsd = reply.CostUsd,
        };
    }
}
