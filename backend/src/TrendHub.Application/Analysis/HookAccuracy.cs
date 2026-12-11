namespace TrendHub.Application.Analysis;

/// <summary>1 video có cả nhãn người gắn và nhãn AI.</summary>
public sealed record LabelPair(string VideoId, string? HumanHook, string? AiHook, string? HumanFormat, string? AiFormat);

public sealed record Confusion(string Human, string Ai, int Count);

/// <summary>
/// Kết quả đo: AI đúng bao nhiêu % so với người. Chỉ tính video mà người ĐÃ gắn nhãn trường đó.
/// TopConfusions: các cặp nhầm nhiều nhất (người nói A, AI nói B) → biết sửa định nghĩa nào trong prompt.
/// </summary>
public sealed record AccuracyReport(
    int Videos, int HookCompared, int HookCorrect, double? HookAccuracy,
    int FormatCompared, int FormatCorrect, double? FormatAccuracy, IReadOnlyList<Confusion> TopConfusions);

public static class HookAccuracy
{
    public static AccuracyReport Compute(IReadOnlyCollection<LabelPair> pairs, int topConfusions = 5)
    {
        var hook = pairs.Where(p => p.HumanHook is not null).ToList();
        var format = pairs.Where(p => p.HumanFormat is not null).ToList();
        var hookOk = hook.Count(p => p.HumanHook == p.AiHook);
        var formatOk = format.Count(p => p.HumanFormat == p.AiFormat);
        var confusions = hook.Where(p => p.HumanHook != p.AiHook)
            .GroupBy(p => (p.HumanHook!, p.AiHook ?? "(trống)"))
            .Select(g => new Confusion(g.Key.Item1, g.Key.Item2, g.Count()))
            .OrderByDescending(c => c.Count).ThenBy(c => c.Human).Take(topConfusions).ToList();
        return new AccuracyReport(
            pairs.Count, hook.Count, hookOk, Ratio(hookOk, hook.Count),
            format.Count, formatOk, Ratio(formatOk, format.Count), confusions);
    }

    private static double? Ratio(int ok, int n) => n == 0 ? null : Math.Round((double)ok / n, 3);
}
