using System.Globalization;
using System.Text;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using TrendHub.Application.Analysis;
using TrendHub.Domain;
using TrendHub.Infrastructure.Dictionary;
using TrendHub.Infrastructure.Jobs;
using TrendHub.Infrastructure.Persistence;

// Endpoint: GET /api/dictionary, /status, /export, /{slug}; POST /api/dictionary/build; GET /api/hooks/map.
// Đọc: analytics.style_dictionary_entry, hook_cluster(+member), video_analysis, video_score_weekly, weekly_hot_sound, core.video/sound.
// Ghi: không trực tiếp — POST /build đẩy DictionaryJob cho Worker. Web: routes/dictionary/index.tsx, dictionary/map.tsx.
namespace TrendHub.Api.Endpoints;

/// <summary>
/// Bước 8: từ điển style (sản phẩm giao cho người làm video), file xuất JSON/Markdown, bản đồ hook, nút dựng lại.
/// </summary>
public static class DictionaryEndpoints
{
    public record ExampleVideo(string VideoId, string Url, string? HookText, string? HookType, string? Format, long Plays);
    public record SuggestedSound(string MusicId, string? Title, string? Author, bool? HasCommerceRight, bool IsHot);
    public record DictionaryEntryDto(
        string Slug, string Kind, string Name, string? DefinitionVi, string? Template, string[] Do, string[] Dont,
        int VideoCount, double? SharePct, double? TrendScore, string? WrittenBy, DateTimeOffset UpdatedAt,
        ExampleVideo[] Examples, SuggestedSound[] Sounds);
    public record DictionaryStatus(
        int Entries, int WithExamples, DateTimeOffset? UpdatedAt, int MapPoints, DateOnly? MapWeek, DictionaryPlan Plan);
    public record DictionaryBuildEnqueued(string JobId, int NeedWriting, decimal EstimateUsd);
    public record HookMapPoint(string VideoId, float X, float Y, long ClusterId, string? HookText, string? HookType, long Plays);
    public record HookMapCluster(long Id, string? Label, bool IsNoise, int Size, string? Example, string? Template, double? TrendScore);
    public record HookMap(DateOnly? Week, HookMapCluster[] Clusters, HookMapPoint[] Points);

    public static void MapDictionaryEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/dictionary").WithTags("Dictionary");

        g.MapGet("/", async (string? kind, TrendHubDbContext db, CancellationToken ct) => await LoadAsync(db, kind, null, ct))
            .WithSummary("Các mục từ điển (kind = hook | format | pacing), kèm video ví dụ và nhạc gợi ý");

        g.MapGet("/status", async (TrendHubDbContext db, DictionaryBuildService service, CancellationToken ct) =>
        {
            var entries = await db.StyleDictionaryEntries.AsNoTracking()
                .Select(e => new { e.UpdatedAt, Examples = e.ExampleVideoIds.Length }).ToListAsync(ct);
            var week = await db.HookClusters.MaxAsync(c => (DateOnly?)c.Week, ct);
            // Số điểm trên bản đồ của tuần mới nhất có cụm
            var points = week is null ? 0 : await db.HookClusterMembers.CountAsync(m => db.HookClusters.Any(c => c.Id == m.ClusterId && c.Week == week), ct);
            return new DictionaryStatus(entries.Count, entries.Count(e => e.Examples >= 3),
                entries.Count == 0 ? null : entries.Max(e => e.UpdatedAt), points, week, await service.PlanAsync(false, ct));
        })
        .WithSummary("Từ điển có bao nhiêu mục, cập nhật lúc nào, lần dựng tới cần AI viết bao nhiêu mục (ước tính tiền)");

        // Tốn tiền chỉ ở phần AI viết chữ, và chỉ cho mục có bộ ví dụ mới (rewrite = true: viết lại hết).
        g.MapPost("/build", async (bool? rewrite, DictionaryBuildService service, IBackgroundJobClient jobs, CancellationToken ct) =>
        {
            // Tính ước tính NGAY để trả về cho web hiện "sẽ viết N mục, ~$X"; việc thật chạy trong Worker
            var plan = await service.PlanAsync(rewrite ?? false, ct);
            var id = jobs.Enqueue<DictionaryJob>(j => j.RunAsync(rewrite ?? false, CancellationToken.None));
            return Results.Accepted($"/api/jobs/{id}", new DictionaryBuildEnqueued(id, plan.NeedWriting, plan.EstimateUsd));
        })
        .Produces<DictionaryBuildEnqueued>(StatusCodes.Status202Accepted)
        .WithSummary("Dựng lại từ điển: gom cụm câu hook (miễn phí) + AI viết mục có ví dụ mới (tốn tiền nếu đã cắm AI)");

        g.MapGet("/export", async (string? format, TrendHubDbContext db, CancellationToken ct) =>
        {
            var entries = await LoadAsync(db, null, null, ct);
            var date = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (string.Equals(format, "md", StringComparison.OrdinalIgnoreCase))
                return Results.File(Encoding.UTF8.GetBytes(ToMarkdown(entries)), "text/markdown; charset=utf-8", $"tu-dien-style-{date}.md");
            return Results.Json(entries, contentType: "application/json; charset=utf-8", statusCode: 200);
        })
        .WithSummary("Tải từ điển: format=json (mặc định) hoặc md (Markdown để gửi người làm video)");

        g.MapGet("/{slug}", async (string slug, TrendHubDbContext db, CancellationToken ct) =>
            (await LoadAsync(db, null, slug, ct)).FirstOrDefault() is { } e ? Results.Ok(e) : Results.NotFound())
            .Produces<DictionaryEntryDto>()
            .Produces(StatusCodes.Status404NotFound)
            .WithSummary("1 mục từ điển");

        app.MapGet("/api/hooks/map", async (TrendHubDbContext db, CancellationToken ct) =>
        {
            var week = await db.HookClusters.MaxAsync(c => (DateOnly?)c.Week, ct);
            if (week is null) return new HookMap(null, [], []);
            var clusters = await db.HookClusters.AsNoTracking().Where(c => c.Week == week).Include(c => c.Members).ToListAsync(ct);
            // Kèm câu hook + kiểu hook + lượt xem cho tooltip khi rê chuột lên từng chấm
            var ids = clusters.SelectMany(c => c.Members.Select(m => m.VideoId)).ToList();
            var info = await AnalysisInfoAsync(db, ids, ct);
            return new HookMap(week,
                clusters.OrderBy(c => c.Label == DictionaryBuildService.NoiseLabel).ThenByDescending(c => c.Size)
                    .Select(c => new HookMapCluster(c.Id, c.Label, c.Label == DictionaryBuildService.NoiseLabel, c.Size, c.Description, c.Template, c.TrendScore))
                    .ToArray(),
                clusters.SelectMany(c => c.Members.Select(m =>
                {
                    var a = info.GetValueOrDefault(m.VideoId);
                    return new HookMapPoint(m.VideoId, m.UmapX ?? 0, m.UmapY ?? 0, c.Id, a?.HookText, a?.HookType, a?.Plays ?? 0);
                })).ToArray());
        })
        .WithTags("Dictionary")
        .WithSummary("Bản đồ hook: mỗi câu hook 1 điểm (UMAP 2D), tô theo cụm (HDBSCAN) của tuần gần nhất");
    }

    private sealed record Info(string? HookText, string? HookType, string? Format, long Plays);

    /// <summary>Câu hook, kiểu hook, format (bản phân tích sâu nếu có) + lượt xem cao nhất, cho danh sách video.</summary>
    private static async Task<Dictionary<string, Info>> AnalysisInfoAsync(TrendHubDbContext db, List<string> ids, CancellationToken ct)
    {
        var version = HookTaxonomy.PromptVersion;
        var rows = await db.VideoAnalyses.AsNoTracking().Where(a => ids.Contains(a.VideoId) && a.PromptVersion == version)
            .Select(a => new { a.VideoId, a.Depth, a.HookText, a.HookTypePrimary, a.Format }).ToListAsync(ct);
        var plays = await db.VideoScores.AsNoTracking().Where(s => ids.Contains(s.VideoId))
            .GroupBy(s => s.VideoId).Select(x => new { x.Key, Plays = x.Max(s => s.Plays) }).ToDictionaryAsync(x => x.Key, x => x.Plays, ct);
        return rows.GroupBy(r => r.VideoId).ToDictionary(x => x.Key, x =>
        {
            var a = x.OrderByDescending(r => r.Depth == AnalysisDepth.Full).First();
            return new Info(a.HookText, a.HookTypePrimary, a.Format, plays.GetValueOrDefault(x.Key));
        });
    }

    /// <summary>Đọc mục từ điển (lọc theo kind hoặc slug) rồi nối thêm thông tin video ví dụ + nhạc gợi ý để web/Markdown hiển thị.</summary>
    private static async Task<List<DictionaryEntryDto>> LoadAsync(TrendHubDbContext db, string? kind, string? slug, CancellationToken ct)
    {
        var q = db.StyleDictionaryEntries.AsNoTracking();
        if (slug is not null) q = q.Where(e => e.Slug == slug);
        if (Enum.TryParse<StyleEntryKind>(kind, ignoreCase: true, out var k)) q = q.Where(e => e.Kind == k);
        var entries = await q.ToListAsync(ct);

        var videoIds = entries.SelectMany(e => e.ExampleVideoIds).Distinct().ToList();
        var musicIds = entries.SelectMany(e => e.SuggestedMusicIds).Distinct().ToList();
        var info = await AnalysisInfoAsync(db, videoIds, ct);
        var urls = await db.Videos.AsNoTracking().Where(v => videoIds.Contains(v.VideoId))
            .ToDictionaryAsync(v => v.VideoId, v => v.Url, ct);
        var sounds = await db.Sounds.AsNoTracking().Where(s => musicIds.Contains(s.MusicId))
            .ToDictionaryAsync(s => s.MusicId, ct);
        var hotWeek = await db.WeeklyHotSounds.MaxAsync(h => (DateOnly?)h.Week, ct);
        var hot = hotWeek is null ? [] : (await db.WeeklyHotSounds.Where(h => h.Week == hotWeek && musicIds.Contains(h.MusicId))
            .Select(h => h.MusicId).ToListAsync(ct)).ToHashSet();
        // Tổng số video đã phân tích → tính "mục này chiếm bao nhiêu % kho"
        var total = await db.VideoAnalyses.Where(a => a.PromptVersion == HookTaxonomy.PromptVersion).Select(a => a.VideoId).Distinct().CountAsync(ct);

        return entries
            .OrderBy(e => e.Kind).ThenByDescending(e => e.VideoCount).ThenByDescending(e => e.TrendScore)
            .Select(e => new DictionaryEntryDto(
                e.Slug, e.Kind.ToString(), e.Name, e.DefinitionVi, e.Template, e.DoList, e.DontList,
                e.VideoCount, total == 0 ? null : Math.Round(100.0 * e.VideoCount / total, 1), e.TrendScore, e.WrittenBy, e.UpdatedAt,
                e.ExampleVideoIds.Select(id =>
                {
                    var a = info.GetValueOrDefault(id);
                    return new ExampleVideo(id, urls.GetValueOrDefault(id) ?? $"https://www.tiktok.com/video/{id}", a?.HookText, a?.HookType, a?.Format, a?.Plays ?? 0);
                }).ToArray(),
                e.SuggestedMusicIds.Where(sounds.ContainsKey).Select(id =>
                {
                    var s = sounds[id];
                    return new SuggestedSound(id, s.Title, s.AuthorName, s.HasCommerceRight, hot.Contains(id));
                }).ToArray()))
            .ToList();
    }

    /// <summary>Xuất từ điển thành file Markdown dễ đọc (gửi qua chat/email cho người làm video).</summary>
    private static string ToMarkdown(List<DictionaryEntryDto> entries)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"# Từ điển style TikTok US — {DateTime.UtcNow.ToString("dd/MM/yyyy", inv)}");
        sb.AppendLine();
        sb.AppendLine("Dựng tự động từ video TikTok US đã phân tích. Nhạc chỉ là **gợi ý tên bài**: khi làm video thương mại, tìm lại bài trong thư viện nhạc thương mại (CML) của TikTok.");
        var kinds = new Dictionary<string, string> { ["Hook"] = "Kiểu hook (3 giây đầu)", ["Format"] = "Format (cách quay)", ["Pacing"] = "Nhịp dựng" };
        foreach (var group in entries.GroupBy(e => e.Kind))
        {
            sb.AppendLine();
            sb.AppendLine($"## {kinds.GetValueOrDefault(group.Key, group.Key)}");
            foreach (var e in group)
            {
                sb.AppendLine();
                sb.AppendLine($"### {e.Name}  `{e.Slug}`");
                sb.AppendLine($"_{e.VideoCount} video{(e.SharePct is { } sh ? $" ({sh.ToString("0.#", inv)}%)" : "")}{(e.TrendScore is { } t ? $" · điểm xu hướng {t.ToString("+0.00;-0.00", inv)}" : "")}_");
                sb.AppendLine();
                if (!string.IsNullOrWhiteSpace(e.DefinitionVi)) sb.AppendLine(e.DefinitionVi).AppendLine();
                if (!string.IsNullOrWhiteSpace(e.Template)) sb.AppendLine($"**Câu mẫu:** `{e.Template}`").AppendLine();
                if (e.Do.Length > 0) { sb.AppendLine("**Nên:**"); foreach (var x in e.Do) sb.AppendLine($"- {x}"); sb.AppendLine(); }
                if (e.Dont.Length > 0) { sb.AppendLine("**Không nên:**"); foreach (var x in e.Dont) sb.AppendLine($"- {x}"); sb.AppendLine(); }
                if (e.Examples.Length > 0)
                {
                    sb.AppendLine("**Video ví dụ:**");
                    foreach (var v in e.Examples)
                        sb.AppendLine($"- [{(string.IsNullOrWhiteSpace(v.HookText) ? v.VideoId : Clip(v.HookText))}]({v.Url}) · {v.Plays.ToString("N0", inv)} view");
                    sb.AppendLine();
                }
                if (e.Sounds.Length > 0)
                {
                    sb.AppendLine("**Nhạc gợi ý:**");
                    foreach (var s in e.Sounds)
                        sb.AppendLine($"- {s.Title ?? s.MusicId}{(s.Author is { } a ? $" — {a}" : "")}{(s.IsHot ? " · hot tuần này" : "")}{(s.HasCommerceRight == true ? " · có cờ thương mại (cần kiểm tra lại)" : "")}");
                    sb.AppendLine();
                }
            }
        }
        return sb.ToString();
    }

    /// <summary>Rút gọn câu hook làm chữ của link Markdown (bỏ xuống dòng, đổi [] để không vỡ cú pháp link).</summary>
    private static string Clip(string s)
    {
        s = s.ReplaceLineEndings(" ").Replace("[", "(").Replace("]", ")").Trim();
        return s.Length > 90 ? s[..90] + "…" : s;
    }
}
