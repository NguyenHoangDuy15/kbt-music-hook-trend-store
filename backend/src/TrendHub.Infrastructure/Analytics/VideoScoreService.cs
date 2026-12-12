using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TrendHub.Application.Analytics;
using TrendHub.Infrastructure.Persistence;

// Đọc: core.video_snapshot, core.video. Ghi: analytics.video_score_weekly.
// Gọi từ: ScoreJob (sau VideoCollectJob hằng tuần), POST /api/analytics/recompute.
// Kết quả là đầu vào của: nhạc hot, snowball, tải MP4 top 10%, ví dụ từ điển, GET /api/videos.
namespace TrendHub.Infrastructure.Analytics;

public sealed record VideoScoreSummary(DateOnly Week, int Videos, int Ranked, int WithDelta);

/// <summary>
/// Chấm điểm mọi video được thấy trong 1 tuần → analytics.video_score_weekly.
///
/// Làm bằng MỘT câu SQL (không kéo dữ liệu về C#): Postgres tính trung bình / độ lệch chuẩn của cả tuần
/// bằng window function (avg(...) over ()), nhanh và đúng kể cả khi có hàng chục nghìn video.
///
/// Công thức (PLAN.md mục 4, đã chỉnh):
///   velocity   = Δplays/Δgiờ nếu có snapshot cũ cách ≥ 12h, không thì plays / tuổi_video_giờ
///   engagement = min(1, (likes + 2·comments + 3·shares + 3·saves) / plays)
///   score      = 0.6·z(ln(1+velocity)) + 0.4·z(engagement)
/// Khác plan: plan cộng thẳng 0.6·log(velocity) + 0.4·engagement rồi mới z. Nhưng log(velocity) ~ 5–12
/// còn engagement ~ 0.05–0.3 → engagement gần như không ảnh hưởng. Chuẩn hóa TỪNG phần trước rồi mới
/// cộng thì trọng số 60/40 mới đúng nghĩa.
///
/// Chạy lại bao nhiêu lần cũng được: xóa điểm của tuần rồi tính lại (idempotent).
/// </summary>
public sealed class VideoScoreService(TrendHubDbContext db, ILogger<VideoScoreService> log)
{
    public async Task<VideoScoreSummary> ComputeAsync(DateOnly week, CancellationToken ct)
    {
        var (from, to) = TrendWeek.Range(week);
        await using var tx = await db.Database.BeginTransactionAsync(ct);   // xóa + chèn: hoặc cả 2, hoặc không

        await db.Database.ExecuteSqlAsync($"delete from analytics.video_score_weekly where week = {week}", ct);

        // ExecuteSqlAsync với chuỗi $"..." → EF biến {week}, {from}, {to} thành THAM SỐ SQL (không nối chuỗi,
        // không có nguy cơ SQL injection).
        var inserted = await db.Database.ExecuteSqlAsync($"""
            with snap as (
                -- Snapshot MỚI NHẤT của mỗi video trong tuần
                select distinct on (s.video_id) s.video_id, s.observed_at,
                       coalesce(s.plays, 0) as plays, coalesce(s.likes, 0) as likes,
                       coalesce(s.comments, 0) as comments, coalesce(s.shares, 0) as shares,
                       coalesce(s.saves, 0) as saves
                from core.video_snapshot s
                where s.observed_at >= {from} and s.observed_at < {to}
                order by s.video_id, s.observed_at desc
            ),
            prev as (
                -- Snapshot cũ hơn ít nhất 12h (có thể ở tuần trước) → tính tốc độ HIỆN TẠI.
                -- 12h: 2 lần chạy cách nhau vài phút (vd chạy thử) cho Δ vô nghĩa → bỏ.
                select distinct on (p.video_id) p.video_id, p.observed_at, coalesce(p.plays, 0) as plays
                from core.video_snapshot p
                join snap n on n.video_id = p.video_id
                where p.observed_at <= n.observed_at - interval '12 hours'
                order by p.video_id, p.observed_at desc
            ),
            base as (
                select n.*, v.is_ad, v.is_branded,
                       -- tuổi tối thiểu 1 giờ: tránh chia cho ~0 với video vừa đăng
                       greatest(extract(epoch from n.observed_at - coalesce(v.created_at_tiktok, v.first_seen_at)) / 3600.0, 1.0) as age_hours,
                       case when p.video_id is not null and n.plays >= p.plays
                            then (n.plays - p.plays) / greatest(extract(epoch from n.observed_at - p.observed_at) / 3600.0, 1.0)
                       end as delta_velocity
                from snap n
                join core.video v on v.video_id = n.video_id
                left join prev p on p.video_id = n.video_id
            ),
            m as (
                select b.*,
                       coalesce(b.delta_velocity, b.plays / b.age_hours) as velocity,
                       case when b.plays > 0
                            then least(1.0, (b.likes + 2 * b.comments + 3 * b.shares + 3 * b.saves)::float8 / b.plays)
                            else 0 end as engagement,
                       (not b.is_ad and not b.is_branded and b.plays > 0) as eligible
                from base b
            ),
            z as (
                -- Trung bình + độ lệch chuẩn của CẢ TUẦN (chỉ video có view) gắn vào từng dòng
                select m.*, ln(1 + m.velocity) as lv,
                       avg(ln(1 + m.velocity)) filter (where m.plays > 0) over () as mu_v,
                       stddev_samp(ln(1 + m.velocity)) filter (where m.plays > 0) over () as sd_v,
                       avg(m.engagement) filter (where m.plays > 0) over () as mu_e,
                       stddev_samp(m.engagement) filter (where m.plays > 0) over () as sd_e
                from m
            ),
            scored as (
                -- nullif(sd, 0): cả tuần chỉ 1 video / mọi video bằng nhau → z = 0 thay vì chia cho 0
                select z.*, 0.6 * coalesce((z.lv - z.mu_v) / nullif(z.sd_v, 0), 0)
                          + 0.4 * coalesce((z.engagement - z.mu_e) / nullif(z.sd_e, 0), 0) as score
                from z
            )
            insert into analytics.video_score_weekly
                (week, video_id, observed_at, plays, likes, comments, shares, saves, age_hours, velocity,
                 velocity_from_delta, engagement, score, eligible, rank, computed_at)
            select {week}, video_id, observed_at, plays, likes, comments, shares, saves, age_hours, velocity,
                   delta_velocity is not null, engagement, score, eligible,
                   -- Chỉ video "sạch" (không quảng cáo/thương hiệu) mới có hạng
                   case when eligible
                        then row_number() over (partition by eligible order by score desc, plays desc, video_id)
                   end,
                   now()
            from scored
            """, ct);

        await tx.CommitAsync(ct);

        var ranked = await db.VideoScores.CountAsync(s => s.Week == week && s.Rank != null, ct);
        var delta = await db.VideoScores.CountAsync(s => s.Week == week && s.VelocityFromDelta, ct);
        log.LogInformation("Điểm video tuần {Week}: {Videos} video, {Ranked} được xếp hạng, {Delta} có tốc độ Δ",
            week, inserted, ranked, delta);
        return new VideoScoreSummary(week, inserted, ranked, delta);
    }
}
