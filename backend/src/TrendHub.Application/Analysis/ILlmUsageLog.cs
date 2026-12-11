namespace TrendHub.Application.Analysis;

/// <summary>1 lần gọi AI trả phí: token + tiền + có lỗi không.</summary>
public sealed record LlmCallRecord(
    string Purpose, string Model, string? Ref,
    long InputTokens, long OutputTokens, long CacheWriteTokens, long CacheReadTokens,
    decimal CostUsd, bool Ok, string? Error = null, string Provider = "anthropic");

/// <summary>
/// Sổ chi phí AI (bảng raw.llm_call). Phích cắm AI gọi hàm này NGAY sau mỗi lần gọi API,
/// nên dù job lỗi giữa chừng thì tiền đã tiêu vẫn được ghi.
/// </summary>
public interface ILlmUsageLog
{
    Task RecordAsync(LlmCallRecord call, CancellationToken ct);
}

/// <summary>Không ghi gì (test, hoặc khi không cần sổ).</summary>
public sealed class NoLlmUsageLog : ILlmUsageLog
{
    public Task RecordAsync(LlmCallRecord call, CancellationToken ct) => Task.CompletedTask;
}
