namespace TrendHub.Application.Analytics;

/// <summary>
/// "Tuần" của kho = thứ 2 → chủ nhật theo GIỜ NEW YORK (thị trường US, job chạy 7:00 sáng thứ 2 giờ NY).
/// Dùng chung cho điểm video, 150 nhạc hot, API (?week=2026-12-07). Hàm thuần → test được mọi múi giờ.
/// </summary>
public static class TrendWeek
{
    /// <summary>Id IANA: chạy được cả macOS/Linux lẫn Windows (.NET 6+ tự đổi tên múi giờ).</summary>
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    /// <summary>Ngày thứ 2 của tuần chứa thời điểm <paramref name="at"/> (tính theo giờ NY).</summary>
    public static DateOnly Of(DateTimeOffset at)
    {
        var local = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Zone).DateTime);
        // DayOfWeek: Sunday = 0 → lùi 6 ngày; Monday = 1 → lùi 0; ...
        var back = ((int)local.DayOfWeek + 6) % 7;
        return local.AddDays(-back);
    }

    /// <summary>
    /// Khoảng [from, to) theo UTC của tuần — để lọc cột timestamptz trong SQL.
    /// Tính offset từng đầu riêng: tuần có ngày đổi giờ mùa hè/đông thì 2 đầu lệch nhau 1 giờ.
    /// </summary>
    public static (DateTimeOffset From, DateTimeOffset To) Range(DateOnly week)
    {
        static DateTimeOffset StartOf(DateOnly d)
        {
            var local = d.ToDateTime(TimeOnly.MinValue);
            return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
        }
        return (StartOf(week), StartOf(week.AddDays(7)));
    }
}
