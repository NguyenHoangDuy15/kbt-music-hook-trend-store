using Microsoft.EntityFrameworkCore;
using TrendHub.Infrastructure.Persistence;

// Endpoint: GET /api/llm/usage?recent=N. Đọc: raw.llm_call (do ClaudeJsonCaller ghi). Không ghi gì.
// Web: components/llm-usage.tsx (ClaudeSpendLine trên Tổng quan, ClaudeUsageSection trên /runs).
namespace TrendHub.Api.Endpoints;

/// <summary>
/// Sổ chi phí AI (raw.llm_call): tổng từ trước tới nay, tháng này, theo tháng × mục đích × model, theo ngày, các lần gọi gần nhất.
/// Tháng/ngày tính theo giờ UTC (giống hóa đơn Anthropic). Token vào = thường + ghi cache + đọc cache.
/// </summary>
public static class LlmUsageEndpoints
{
    public record LlmTotals(int Calls, int Failed, long InputTokens, long OutputTokens, decimal CostUsd);
    public record LlmMonthRow(string Month, string Purpose, string Model, int Calls, int Failed, long InputTokens, long OutputTokens, decimal CostUsd);
    public record LlmDayRow(DateOnly Day, int Calls, decimal CostUsd);
    public record LlmCallDto(long Id, DateTimeOffset At, string Purpose, string Model, string? Ref,
        long InputTokens, long OutputTokens, decimal CostUsd, bool Ok, string? Error);
    public record LlmUsage(LlmTotals AllTime, LlmTotals ThisMonth, LlmMonthRow[] ByMonth, LlmDayRow[] Daily, LlmCallDto[] Recent);

    public static void MapLlmUsageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/llm/usage", async (int? recent, TrendHubDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var now = clock.GetUtcNow();
            var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
            var since = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddDays(-29);   // 30 ngày gần nhất, tính cả hôm nay

            // 1 câu SQL GROUP BY (năm, tháng, mục đích, model) → mọi tổng khác (từ trước tới nay, tháng này) cộng từ đây trong C#
            var groups = await db.LlmCalls.AsNoTracking()
                .GroupBy(c => new { c.At.Year, c.At.Month, c.Purpose, c.Model })
                .Select(g => new
                {
                    g.Key.Year, g.Key.Month, g.Key.Purpose, g.Key.Model,
                    Calls = g.Count(), Failed = g.Count(c => !c.Ok),
                    In = g.Sum(c => c.InputTokens + c.CacheWriteTokens + c.CacheReadTokens),
                    Out = g.Sum(c => c.OutputTokens), Cost = g.Sum(c => c.CostUsd),
                }).ToListAsync(ct);
            var months = groups
                .Select(g => new LlmMonthRow($"{g.Year:0000}-{g.Month:00}", g.Purpose, g.Model, g.Calls, g.Failed, g.In, g.Out, g.Cost))
                .OrderByDescending(r => r.Month).ThenByDescending(r => r.CostUsd).ToArray();

            static LlmTotals Sum(IEnumerable<LlmMonthRow> rows)
            {
                var l = rows.ToList();
                return new LlmTotals(l.Sum(r => r.Calls), l.Sum(r => r.Failed), l.Sum(r => r.InputTokens), l.Sum(r => r.OutputTokens), l.Sum(r => r.CostUsd));
            }
            var thisMonth = $"{monthStart.Year:0000}-{monthStart.Month:00}";

            var daily = (await db.LlmCalls.AsNoTracking().Where(c => c.At >= since)
                    .GroupBy(c => new { c.At.Year, c.At.Month, c.At.Day })
                    .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Day, Calls = g.Count(), Cost = g.Sum(c => c.CostUsd) })
                    .ToListAsync(ct))
                .Select(d => new LlmDayRow(new DateOnly(d.Year, d.Month, d.Day), d.Calls, d.Cost))
                .OrderBy(d => d.Day).ToArray();

            var last = await db.LlmCalls.AsNoTracking().OrderByDescending(c => c.At).ThenByDescending(c => c.Id)
                .Take(Math.Clamp(recent ?? 50, 1, 500))
                .Select(c => new LlmCallDto(c.Id, c.At, c.Purpose, c.Model, c.Ref,
                    c.InputTokens + c.CacheWriteTokens + c.CacheReadTokens, c.OutputTokens, c.CostUsd, c.Ok, c.Error))
                .ToArrayAsync(ct);

            return new LlmUsage(Sum(months), Sum(months.Where(m => m.Month == thisMonth)), months, daily, last);
        })
        .WithTags("Analysis")
        .WithSummary("Chi phí Claude: tổng, tháng này, theo tháng/mục đích/model, 30 ngày gần nhất, các lần gọi gần nhất");
    }
}
