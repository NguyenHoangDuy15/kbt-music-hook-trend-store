namespace TrendHub.Domain.Raw;

/// <summary>
/// Một lần gọi nguồn dữ liệu (một "run" Apify). Là "sổ cái" để:
///  - biết dữ liệu nào đến từ lần chạy nào (truy vết),
///  - cộng chi phí tháng cho BudgetGuard (giữ dưới $5 Apify Free).
/// Schema: raw
/// </summary>
public class IngestRun
{
    public long Id { get; set; }
    public required string Source { get; set; }          // vd "apify"
    public string? Actor { get; set; }                   // vd "khadinakbar~tiktok-sound-scraper"
    public IngestTrigger Trigger { get; set; }
    public string? ParamsJson { get; set; }              // input đã gửi cho actor (jsonb)
    public string? ApifyRunId { get; set; }
    public string? DatasetId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public IngestStatus Status { get; set; }
    public int ItemCount { get; set; }
    public decimal CostUsd { get; set; }
    public string? Error { get; set; }
    public string? RequestedBy { get; set; }             // "schedule" hoặc tên người bấm nút
}

/// <summary>
/// Dữ liệu GỐC nguyên văn từ vendor (mỗi dòng = 1 item của dataset Apify).
/// Nguyên tắc "lưu raw trước, chuẩn hóa sau": sửa parser thì chạy lại từ đây, không tốn credit.
/// </summary>
public class VendorPayload
{
    public long Id { get; set; }
    public long RunId { get; set; }
    public IngestRun? Run { get; set; }
    public required string Source { get; set; }
    public required string PayloadJson { get; set; }     // jsonb
    public DateTimeOffset ObservedAt { get; set; }
}
