using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using TrendHub.Application.Analytics;
using TrendHub.Domain.Analytics;
using TrendHub.Infrastructure.Persistence;

// Đọc: core.sound_chart_entry, raw.ingest_run, analytics.video_score_weekly, core.video, core.sound.
// Ghi: analytics.weekly_hot_sound. Gọi từ: WeeklyHotSoundJob (sau ScoreJob), POST /api/analytics/recompute, nút "Lấy thêm nhạc".
// Đọc bởi: GET /api/sounds/hot (+ export.csv), VideoCollectPlanner (nhạc hot → seed tìm video), DictionaryBuildService (nhạc gợi ý).
namespace TrendHub.Infrastructure.Analytics;

public sealed record HotSoundSummary(DateOnly Week, int Candidates, int Saved, int FromChart, int FromVideosOnly);

/// <summary>
/// Danh sách 150 nhạc hot của tuần → analytics.weekly_hot_sound.
///   1. SQL gom số liệu từng bài: hạng chart tốt nhất trong tuần + số video dùng bài (từ điểm video tuần đó)
///   2. C# chấm điểm bằng Scoring.SoundScore (hàm thuần, có test) và lấy top 150
///   3. Xóa danh sách cũ của tuần → ghi danh sách mới (idempotent)
/// Phải chạy SAU VideoScoreService (cần analytics.video_score_weekly của tuần).
/// </summary>
public sealed class HotSoundService(TrendHubDbContext db, IOptions<AnalyticsOptions> options, ILogger<HotSoundService> log)
{
    public async Task<HotSoundSummary> ComputeAsync(DateOnly week, CancellationToken ct)
    {
        var stats = await LoadStatsAsync(week, ct);
        var ranked = Scoring.RankHotSounds(stats, options.Value.HotSoundCount);

        // Xóa + chèn trong 1 transaction: người đang xem web không bao giờ thấy danh sách rỗng giữa chừng
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.WeeklyHotSounds.Where(h => h.Week == week).ExecuteDeleteAsync(ct);
        db.WeeklyHotSounds.AddRange(ranked.Select(r => new WeeklyHotSound
        {
            Week = week, Rank = r.Rank, MusicId = r.Stats.MusicId, SoundScore = Math.Round(r.Score, 4),
            Sources = Scoring.Sources(r.Stats), BestChartRank = r.Stats.BestChartRank,
            UsVideoCount = r.Stats.VideoCount, VideoPlays = r.Stats.VideoPlays, IsNew = r.Stats.IsNew,
            IsCommerceMusic = r.Stats.IsCommerceMusic,
        }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var fromChart = ranked.Count(r => r.Stats.BestChartRank is not null);
        log.LogInformation("Nhạc hot tuần {Week}: {Candidates} ứng viên → lưu {Saved} ({Chart} từ chart, {Video} chỉ từ video)",
            week, stats.Count, ranked.Count, fromChart, ranked.Count - fromChart);
        return new HotSoundSummary(week, stats.Count, ranked.Count, fromChart, ranked.Count - fromChart);
    }

    /// <summary>
    /// 1 câu SQL: FULL JOIN "bài trong chart tuần này" với "bài được video tuần này dùng"
    /// → bài chỉ có ở 1 trong 2 phía vẫn là ứng viên.
    /// Đọc bằng ADO.NET (DbDataReader) vì kết quả không phải entity EF.
    /// </summary>
    private async Task<List<SoundWeekStats>> LoadStatsAsync(DateOnly week, CancellationToken ct)
    {
        var (from, to) = TrendWeek.Range(week);
        const string sql = """
            with chart as (
                select e.music_id,
                       min(e.rank) as best_rank,
                       array_agg(distinct lower(e.chart)) as charts,     -- "Top50" → "top50"
                       bool_or(e.is_new) as is_new,
                       bool_or(r.trigger = 'Manual') as manual           -- có từ nút "Lấy thêm nhạc hot mới"
                from core.sound_chart_entry e
                join raw.ingest_run r on r.id = e.run_id
                where e.observed_at >= @from and e.observed_at < @to
                group by e.music_id
            ),
            usage as (
                select v.music_id, count(*) as video_count, sum(sc.plays) as plays
                from analytics.video_score_weekly sc
                join core.video v on v.video_id = sc.video_id
                -- Chỉ đếm video "sạch" (eligible = không quảng cáo, không nội dung thương hiệu): lần chạy thật đầu
                -- tiên, nhạc của tài khoản TikTok Shop lọt vào top 150 chỉ nhờ video bán hàng.
                where sc.week = @week and sc.eligible and v.music_id is not null
                group by v.music_id
            )
            select coalesce(c.music_id, u.music_id), c.best_rank, coalesce(c.charts, '{}'),
                   coalesce(c.manual, false), coalesce(c.is_new, false),
                   coalesce(u.video_count, 0)::int, coalesce(u.plays, 0)::bigint, s.is_commerce_music
            from chart c
            full join usage u on u.music_id = c.music_id
            left join core.sound s on s.music_id = coalesce(c.music_id, u.music_id)
            """;

        // Dùng chung kết nối của DbContext (để nằm trong cùng transaction nếu có)
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await db.Database.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.Add(new NpgsqlParameter("from", from));
        cmd.Parameters.Add(new NpgsqlParameter("to", to));
        cmd.Parameters.Add(new NpgsqlParameter("week", week));

        var list = new List<SoundWeekStats>();
        await using DbDataReader r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new SoundWeekStats(
                MusicId: r.GetString(0),
                BestChartRank: r.IsDBNull(1) ? null : r.GetInt32(1),
                Charts: r.GetFieldValue<string[]>(2),
                FromManualRefresh: r.GetBoolean(3),
                IsNew: r.GetBoolean(4),
                VideoCount: r.GetInt32(5),
                VideoPlays: r.GetInt64(6),
                IsCommerceMusic: r.IsDBNull(7) ? null : r.GetBoolean(7)));
        return list;
    }
}
