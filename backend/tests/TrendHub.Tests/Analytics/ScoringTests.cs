using TrendHub.Application.Analytics;

namespace TrendHub.Tests.Analytics;

/// <summary>Hàm thuần: tuần theo giờ New York, công thức điểm nhạc, chọn seed snowball.</summary>
public sealed class ScoringTests
{
    [Fact]
    public void Week_is_monday_in_new_york_time()
    {
        // Thứ 2 02:00 UTC = chủ nhật 21:00 giờ NY (EST, UTC-5) → vẫn thuộc tuần BẮT ĐẦU thứ 2 TRƯỚC
        Assert.Equal(new DateOnly(2026, 12, 7), TrendWeek.Of(new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero)));
        // Thứ 2 07:00 NY (12:00 UTC) = giờ job chạy → tuần mới
        Assert.Equal(new DateOnly(2026, 12, 14), TrendWeek.Of(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Week_range_follows_daylight_saving()
    {
        // Tuần 2/3/2026: chủ nhật 8/3 đổi sang giờ mùa hè → đầu tuần UTC-5, cuối tuần UTC-4
        var (from, to) = TrendWeek.Range(new DateOnly(2026, 3, 2));
        Assert.Equal(new DateTimeOffset(2026, 3, 2, 5, 0, 0, TimeSpan.Zero), from);
        Assert.Equal(new DateTimeOffset(2026, 3, 9, 4, 0, 0, TimeSpan.Zero), to);
    }

    private static SoundWeekStats Stats(string id, int? rank = null, int videos = 0, long plays = 0, bool isNew = false,
        string[]? charts = null, bool manual = false) =>
        new(id, rank, charts ?? (rank is null ? [] : ["top50"]), manual, isNew, videos, plays, null);

    [Fact]
    public void Sound_score_matches_formula()
    {
        // 3 (chart) + 2·(101−1)/100 + ln(1+0) + 1 (mới) = 6
        Assert.Equal(6.0, Scoring.SoundScore(Stats("a", rank: 1, isNew: true)), 6);
        // chỉ từ video: ln(1+9)
        Assert.Equal(Math.Log(10), Scoring.SoundScore(Stats("b", videos: 9)), 6);
    }

    [Fact]
    public void Ranking_prefers_chart_then_breaks_ties_by_plays_and_caps_at_max()
    {
        var ranked = Scoring.RankHotSounds(
        [
            Stats("video-only-big", videos: 50),          // ln(51) ≈ 3.93
            Stats("chart-50", rank: 50),                  // 3 + 1.02 = 4.02
            Stats("tie-low", videos: 1, plays: 10),
            Stats("tie-high", videos: 1, plays: 999),
        ], max: 3);

        Assert.Equal(["chart-50", "video-only-big", "tie-high"], ranked.Select(r => r.Stats.MusicId));
        Assert.Equal([1, 2, 3], ranked.Select(r => r.Rank));
    }

    [Fact]
    public void Sources_explain_why_a_sound_is_listed()
    {
        Assert.Equal(["top50", "viral50", "manual_refresh", "video_usage"],
            Scoring.Sources(Stats("a", rank: 3, videos: 2, charts: ["top50", "viral50"], manual: true)));
    }

    [Fact]
    public void Snowball_skips_generic_branded_existing_and_rare_tags()
    {
        var counts = new Dictionary<string, int>
        {
            ["fyp"] = 40, ["lunchinmycity"] = 12, ["cozyvibes"] = 7, ["jcppartner"] = 9,
            ["holidayhaul"] = 8, ["rare"] = 2, ["ab"] = 10, ["winterarc"] = 7,
        };
        var picked = Snowball.Select(counts, new HashSet<string> { "holidayhaul" }, max: 2, minVideos: 3);

        // fyp: chung chung · jcppartner: thương hiệu · holidayhaul: đã là seed · rare: < 3 · ab: < 3 ký tự
        // cozyvibes = winterarc = 7 → thứ tự chữ cái
        Assert.Equal(["lunchinmycity", "cozyvibes"], picked.Select(p => p.Tag));
        Assert.Equal([1, 2], picked.Select(p => p.Rank));
    }
}
