using System.ComponentModel;
using Hangfire;
using TrendHub.Infrastructure.Dictionary;

namespace TrendHub.Infrastructure.Jobs;

/// <summary>
/// Bước 8: dựng từ điển style. Nối sau phân loại hook trong chuỗi hằng tuần, và có nút bấm trên trang /dictionary.
/// Không tự retry: phần viết chữ gọi AI trả phí; lỗi thì lần sau làm tiếp (mục đã viết không viết lại).
/// </summary>
public sealed class DictionaryJob(DictionaryBuildService service)
{
    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 30 * 60)]
    [DisplayName("Dựng từ điển style (viết lại hết: {0})")]
    public Task<DictionaryBuildSummary> RunAsync(bool rewrite, CancellationToken ct) => service.RunAsync(rewrite, ct);
}
