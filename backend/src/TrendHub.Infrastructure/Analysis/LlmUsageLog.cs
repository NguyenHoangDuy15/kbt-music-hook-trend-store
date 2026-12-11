using Microsoft.Extensions.DependencyInjection;
using TrendHub.Application.Analysis;
using TrendHub.Domain.Raw;
using TrendHub.Infrastructure.Persistence;

namespace TrendHub.Infrastructure.Analysis;

/// <summary>
/// Ghi sổ chi phí AI vào raw.llm_call. Mỗi lần ghi mở DbContext RIÊNG (scope mới):
///   - phích AI là singleton nên không giữ DbContext (scoped) được;
///   - job đang lưu dở/lỗi (ChangeTracker.Clear) không kéo theo dòng sổ → tiền đã tiêu luôn được ghi.
/// </summary>
public sealed class LlmUsageLog(IServiceScopeFactory scopes, TimeProvider clock) : ILlmUsageLog
{
    public async Task RecordAsync(LlmCallRecord c, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TrendHubDbContext>();
        db.LlmCalls.Add(new LlmCall
        {
            At = clock.GetUtcNow(),
            Purpose = c.Purpose,
            Provider = c.Provider,
            Model = c.Model,
            Ref = c.Ref,
            InputTokens = c.InputTokens,
            OutputTokens = c.OutputTokens,
            CacheWriteTokens = c.CacheWriteTokens,
            CacheReadTokens = c.CacheReadTokens,
            CostUsd = Math.Round(c.CostUsd, 6),
            Ok = c.Ok,
            Error = c.Error is { Length: > 500 } e ? e[..500] : c.Error,
        });
        // Lưu kể cả khi job bị hủy: tiền đã tiêu rồi
        await db.SaveChangesAsync(CancellationToken.None);
    }
}
