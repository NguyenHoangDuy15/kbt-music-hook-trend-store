namespace TrendHub.Domain.Raw;

/// <summary>
/// Sổ chi phí AI: MỖI lần gọi API Claude (hoặc AI trả phí khác) ghi đúng 1 dòng, kể cả lần lỗi.
/// Nằm ở schema raw (như ingest_run của Apify) vì đây là sự kiện đã xảy ra, không tính lại được.
/// Tổng tiền tháng = SUM(cost_usd) theo at.
/// </summary>
public class LlmCall
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    /// <summary>Gọi để làm gì: "hook-full" | "hook-metadata" | "dictionary" | "backfill" ...</summary>
    public required string Purpose { get; set; }
    public required string Provider { get; set; }        // "anthropic"
    public required string Model { get; set; }           // vd "claude-haiku-5-5"
    /// <summary>Gọi cho cái gì: video_id, slug mục từ điển...</summary>
    public string? Ref { get; set; }
    /// <summary>Token vào không qua cache (giá gốc).</summary>
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    /// <summary>Token ghi vào cache (giá ×1,25) và đọc từ cache (giá ×0,1).</summary>
    public long CacheWriteTokens { get; set; }
    public long CacheReadTokens { get; set; }
    public decimal CostUsd { get; set; }
    /// <summary>false = lỗi (key sai, từ chối, hết token...). Lỗi trước khi Anthropic xử lý thì CostUsd = 0.</summary>
    public bool Ok { get; set; }
    public string? Error { get; set; }
}
