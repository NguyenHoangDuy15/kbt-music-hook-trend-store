using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pgvector;
using TrendHub.Application.Analysis;
using TrendHub.Application.Dictionary;
using TrendHub.Domain;
using TrendHub.Domain.Analytics;
using TrendHub.Infrastructure.Analysis;
using TrendHub.Infrastructure.Persistence;

// Bước 8: dựng từ điển style + bản đồ hook. Đọc analytics.video_analysis (+ điểm, media feature, core.sound, nhạc hot);
// ghi analytics.style_dictionary_entry, hook_embedding, hook_cluster, hook_cluster_member.
// Gọi từ: DictionaryJob (cuối chuỗi hằng tuần, POST /api/dictionary/build); PlanAsync phục vụ GET /api/dictionary/status.
namespace TrendHub.Infrastructure.Dictionary;

public sealed record DictionaryBuildSummary(
    string Writer, bool WriterReady, int AnalyzedVideos, int Entries, int Written, int Reused, int Fallback, int Failed,
    int Clusters, int MapPoints, string? Note, long InputTokens = 0, long OutputTokens = 0, decimal CostUsd = 0);

/// <summary>Trước khi bấm nút: bao nhiêu mục, bao nhiêu mục cần AI viết (tốn tiền), ước tính bao nhiêu.</summary>
public sealed record DictionaryPlan(
    int AnalyzedVideos, int Entries, int NeedWriting, decimal EstimateUsd, decimal UsdPerEntry,
    string Writer, string WriterModel, bool WriterReady, string? NotReadyReason);

/// <summary>
/// Bước 8: dựng từ điển style từ kết quả phân tích hook (Bước 7).
///
///   1. Gom cụm (miễn phí, Python): nhúng câu hook → UMAP → HDBSCAN → hook_embedding + hook_cluster (bản đồ hook).
///   2. Chia nhóm theo NHÃN đã có: mỗi kiểu hook / format / nhịp có ≥ MinExamples video → 1 mục từ điển.
///      Dùng nhãn (không dùng cụm) làm mục vì slug ổn định giữa các tuần → so được "kiểu nào đang lên".
///   3. Mỗi mục: video ví dụ (điểm cao nhất), nhạc gợi ý (ưu tiên bài hot + có quyền thương mại), trend_score.
///   4. AI viết chữ (tên, định nghĩa, câu mẫu [..], nên/không nên) CHỈ cho mục có bộ ví dụ mới
///      → chạy lại khi không có gì đổi thì $0.
///   AI chưa cắm → mục vẫn có, chữ lấy từ định nghĩa của bộ nhãn.
/// </summary>
public sealed class DictionaryBuildService(
    TrendHubDbContext db, IDictionaryWriter writer, IHookClusterer clusterer,
    IOptions<DictionaryOptions> options, IOptions<AnalysisOptions> analysisOptions,
    TimeProvider clock, ILogger<DictionaryBuildService> log)
{
    /// <summary>Nhãn của "cụm" gom các câu hook lạc loài (HDBSCAN trả -1).</summary>
    public const string NoiseLabel = "_noise";

    /// <summary>1 video đã phân tích + số liệu cần để xếp hạng ví dụ và chọn nhạc.</summary>
    private sealed record Member(VideoAnalysis A, string? Caption, string? MusicId, long Plays, double? Score, Pacing? Pacing);

    /// <summary>Kế hoạch cho 1 mục: dữ liệu gửi AI, ví dụ hiển thị, nhạc gợi ý, dấu vân tay và có cần AI viết lại không.</summary>
    private sealed record Planned(
        EntryBrief Brief, string[] ShowIds, string[] MusicIds, double? Trend, string Key,
        StyleDictionaryEntry? Existing, string? CommonTemplate, bool NeedWriting);

    /// <summary>Chỉ TÍNH (không ghi gì, không gọi AI): dùng cho nút "Dựng lại từ điển" hiện ước tính tiền trước khi bấm.</summary>
    public async Task<DictionaryPlan> PlanAsync(bool rewrite, CancellationToken ct)
    {
        var members = await LoadMembersAsync(ct);
        var plan = await PlanEntriesAsync(members, rewrite, ct);
        var need = writer.IsReady ? plan.Count(p => p.NeedWriting) : 0;
        return new DictionaryPlan(members.Count, plan.Count, need, need * writer.EstimatedUsdPerEntry, writer.EstimatedUsdPerEntry,
            writer.Name, writer.Model, writer.IsReady, writer.NotReadyReason);
    }

    /// <summary>Dựng thật. rewrite = true → bắt AI viết lại mọi mục (kể cả mục không đổi ví dụ).</summary>
    public async Task<DictionaryBuildSummary> RunAsync(bool rewrite, CancellationToken ct)
    {
        var members = await LoadMembersAsync(ct);
        var notes = new List<string>();
        if (!writer.IsReady)
            notes.Add($"Chưa gắn AI viết từ điển (Dictionary:Writer = \"{writer.Name}\"{(writer.NotReadyReason is { } why ? ", " + why : "")}) → dùng định nghĩa có sẵn của bộ nhãn.");

        // Gom cụm lỗi (Python/uv thiếu, model chưa tải...) KHÔNG làm hỏng từ điển: bản đồ giữ kết quả cũ
        int clusters = 0, points = 0;
        try
        {
            (clusters, points) = await ClusterAsync(members, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            log.LogWarning(e, "Gom cụm hook lỗi — bỏ qua bản đồ, vẫn dựng từ điển");
            notes.Add($"Gom cụm lỗi (bản đồ hook giữ kết quả cũ): {e.Message}");
        }

        var plan = await PlanEntriesAsync(members, rewrite, ct);
        int written = 0, reused = 0, fallback = 0, failed = 0;
        long input = 0, output = 0;
        decimal cost = 0;
        string? firstError = null;
        var now = clock.GetUtcNow();

        foreach (var p in plan)
        {
            // Phần số liệu (ví dụ, nhạc, điểm) luôn cập nhật; phần chữ chỉ đổi khi AI viết mới
            var b = p.Brief;
            var entry = p.Existing;
            if (entry is null)
                db.StyleDictionaryEntries.Add(entry = new StyleDictionaryEntry { Slug = b.Slug, Name = b.LabelVi });
            entry.Kind = b.Kind;
            entry.VideoCount = b.VideoCount;
            entry.ExampleVideoIds = p.ShowIds;
            entry.SuggestedMusicIds = p.MusicIds;
            entry.TrendScore = p.Trend;
            entry.UpdatedAt = now;

            if (!p.NeedWriting) reused++;   // bộ ví dụ y như lần trước → giữ chữ cũ, không tốn tiền
            else if (writer.IsReady)
            {
                try
                {
                    var t = await writer.WriteAsync(b, ct);
                    input += t.InputTokens;
                    output += t.OutputTokens;
                    cost += t.CostUsd;
                    entry.Name = string.IsNullOrWhiteSpace(t.NameVi) ? b.LabelVi : t.NameVi;
                    entry.DefinitionVi = string.IsNullOrWhiteSpace(t.DefinitionVi) ? b.Definition : t.DefinitionVi;
                    entry.Template = t.Template ?? p.CommonTemplate;
                    entry.DoList = t.Do;
                    entry.DontList = t.Dont;
                    entry.WrittenBy = writer.Model;
                    entry.ExampleKey = p.Key;
                    written++;
                }
                catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    failed++;
                    firstError ??= e.Message;
                    log.LogWarning("Viết mục {Slug} lỗi: {Error}", b.Slug, e.Message);
                    if (entry.WrittenBy is null) ApplyFallback(entry, p);   // có chữ cũ thì giữ
                }
            }
            else if (entry.WrittenBy is null)
            {
                ApplyFallback(entry, p);
                fallback++;
            }
            else reused++;   // chưa có AI nhưng đã có chữ AI viết lần trước → giữ

            await db.SaveChangesAsync(ct);   // lưu từng mục: lỗi giữa chừng không mất mục đã viết (đã trả tiền)
        }

        // Kiểu nào không còn đủ ví dụ → bỏ khỏi từ điển (từ điển phản ánh dữ liệu hiện tại)
        var keep = plan.Select(p => p.Brief.Slug).ToList();
        await db.StyleDictionaryEntries.Where(e => !keep.Contains(e.Slug)).ExecuteDeleteAsync(ct);

        if (firstError is not null) notes.Add($"Lỗi đầu tiên: {firstError}");
        var summary = new DictionaryBuildSummary(writer.Name, writer.IsReady, members.Count, plan.Count, written, reused, fallback,
            failed, clusters, points, notes.Count == 0 ? null : string.Join(" ", notes), input, output, Math.Round(cost, 4));
        log.LogInformation(
            "Từ điển: {Entries} mục ({Written} AI viết mới, {Reused} giữ, {Fallback} chữ có sẵn, {Failed} lỗi), {Clusters} cụm / {Points} điểm, tốn ${Cost}",
            plan.Count, written, reused, fallback, failed, clusters, points, summary.CostUsd);
        return summary;
    }

    /// <summary>Không có AI: lấy tên + định nghĩa trong bộ nhãn, câu mẫu phổ biến nhất. ExampleKey = null để lần có AI sẽ viết.</summary>
    private static void ApplyFallback(StyleDictionaryEntry entry, Planned p)
    {
        entry.Name = p.Brief.LabelVi;
        entry.DefinitionVi = p.Brief.Definition;
        entry.Template = p.CommonTemplate;
        entry.DoList = [];
        entry.DontList = [];
        entry.ExampleKey = null;
    }

    /// <summary>Mỗi video 1 kết quả phân tích (bộ nhãn hiện tại; ưu tiên phân tích sâu) + điểm, lượt xem, nhịp, nhạc.</summary>
    private async Task<List<Member>> LoadMembersAsync(CancellationToken ct)
    {
        var version = HookTaxonomy.PromptVersion;
        var rows = await db.VideoAnalyses.AsNoTracking().Where(a => a.PromptVersion == version).ToListAsync(ct);
        // 1 video có thể có cả kết quả Full và Metadata → lấy Full, rồi lấy lần mới nhất
        var latest = rows.GroupBy(a => a.VideoId)
            .Select(g => g.OrderByDescending(a => a.Depth == AnalysisDepth.Full).ThenByDescending(a => a.AnalyzedAt).First())
            .ToList();
        var ids = latest.Select(a => a.VideoId).ToList();

        var videos = await db.Videos.AsNoTracking().Where(v => ids.Contains(v.VideoId))
            .Select(v => new { v.VideoId, v.Caption, v.MusicId }).ToDictionaryAsync(v => v.VideoId, ct);
        // Video xuất hiện nhiều tuần → lấy điểm/lượt xem cao nhất từng đạt
        var scores = await db.VideoScores.AsNoTracking().Where(s => ids.Contains(s.VideoId))
            .GroupBy(s => s.VideoId)
            .Select(g => new { VideoId = g.Key, Score = g.Max(s => s.Score), Plays = g.Max(s => s.Plays) })
            .ToDictionaryAsync(x => x.VideoId, ct);
        var pacing = await db.VideoMediaFeatures.AsNoTracking().Where(f => ids.Contains(f.VideoId))
            .Select(f => new { f.VideoId, f.Pacing }).ToDictionaryAsync(x => x.VideoId, x => x.Pacing, ct);

        return latest.Select(a =>
        {
            videos.TryGetValue(a.VideoId, out var v);
            var s = scores.GetValueOrDefault(a.VideoId);
            return new Member(a, v?.Caption, v?.MusicId, s?.Plays ?? 0, s?.Score, pacing.GetValueOrDefault(a.VideoId));
        }).ToList();
    }

    /// <summary>Chia video thành mục (Groups), chọn ví dụ + nhạc + điểm cho từng mục, so dấu vân tay để biết mục nào cần AI viết.</summary>
    private async Task<List<Planned>> PlanEntriesAsync(List<Member> members, bool rewrite, CancellationToken ct)
    {
        var o = options.Value;
        var existing = await db.StyleDictionaryEntries.ToDictionaryAsync(e => e.Slug, ct);

        // Nhạc: chỉ gợi ý bài đã biết (có trong core.sound), không phải "original sound" (không có giấy phép).
        // Dữ liệu thật: nhiều bài "original sound - <tên>" có is_original = null → lọc thêm theo tên bài.
        var musicIds = members.Select(m => m.MusicId).OfType<string>().Distinct().ToList();
        var sounds = (await db.Sounds.AsNoTracking().Where(s => musicIds.Contains(s.MusicId))
                .Select(s => new { s.MusicId, s.IsOriginal, s.HasCommerceRight, s.Title }).ToListAsync(ct))
            .Where(s => s.IsOriginal != true && !IsOriginalTitle(s.Title))
            .ToDictionary(s => s.MusicId);
        var hotWeek = await db.WeeklyHotSounds.MaxAsync(h => (DateOnly?)h.Week, ct);
        var hot = hotWeek is null ? [] : (await db.WeeklyHotSounds.Where(h => h.Week == hotWeek)
            .Select(h => h.MusicId).ToListAsync(ct)).ToHashSet();

        var plan = new List<Planned>();
        foreach (var (kind, label, vi, definition, group) in Groups(members))
        {
            if (group.Count < o.MinExamples) continue;   // quá ít video → chưa đủ để gọi là "một kiểu"
            var slug = $"{kind.ToString().ToLowerInvariant()}-{label.Replace('_', '-')}";
            // Ví dụ tốt nhất = điểm tuần cao nhất, bằng điểm thì nhiều view hơn
            var ranked = group.OrderByDescending(m => m.Score ?? double.MinValue).ThenByDescending(m => m.Plays).ToList();
            var examples = ranked.Take(o.ExamplesPerEntry).Select(m => new EntryExample(
                m.A.VideoId, m.A.HookText, m.A.HookTemplate, m.A.OnScreenText, m.Caption,
                m.A.HookTypePrimary, m.A.Format, m.Pacing?.ToString().ToLowerInvariant(), m.A.Emotion, m.Plays)).ToList();

            // Nhạc gợi ý: bài đang hot tuần này > có quyền thương mại > được nhiều video trong mục dùng
            var music = group.Where(m => m.MusicId is not null && sounds.ContainsKey(m.MusicId))
                .GroupBy(m => m.MusicId!)
                .OrderByDescending(g => hot.Contains(g.Key))
                .ThenByDescending(g => sounds[g.Key].HasCommerceRight == true)
                .ThenByDescending(g => g.Count())
                .Take(o.SuggestedSounds).Select(g => g.Key).ToArray();

            var scored = group.Where(m => m.Score is not null).ToList();
            double? trend = scored.Count == 0 ? null : Math.Round(scored.Average(m => m.Score!.Value), 3);
            // Câu mẫu dự phòng (khi chưa có AI): khuôn câu hook xuất hiện nhiều nhất trong mục
            var commonTemplate = kind == StyleEntryKind.Hook
                ? group.Select(m => m.A.HookTemplate).Where(t => !string.IsNullOrWhiteSpace(t))
                    .GroupBy(t => t!).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault()
                : null;

            // Dấu vân tay = phiên bản prompt + model + slug + danh sách video ví dụ. Không đổi → không gọi AI lại
            var key = Fingerprint($"{DictionaryPrompt.Version}|{writer.Model}|{slug}|{string.Join(',', examples.Select(e => e.VideoId))}");
            var old = existing.GetValueOrDefault(slug);
            var need = rewrite || old is null || old.WrittenBy is null || old.ExampleKey != key;
            plan.Add(new Planned(
                new EntryBrief(kind, slug, label, vi, definition, group.Count, members.Count, examples),
                ranked.Take(o.ShowExamples).Select(m => m.A.VideoId).ToArray(), music, trend, key, old, commonTemplate, need));
        }
        return plan.OrderBy(p => p.Brief.Kind).ThenByDescending(p => p.Brief.VideoCount).ToList();
    }

    /// <summary>3 cách chia mục: theo kiểu hook chính, theo format, theo nhịp (pacing). Nhãn "other" bị bỏ.</summary>
    private IEnumerable<(StyleEntryKind Kind, string Label, string Vi, string Definition, List<Member> Group)> Groups(List<Member> members)
    {
        foreach (var g in members.Where(m => m.A.HookTypePrimary is { } h && h != HookTaxonomy.Other).GroupBy(m => m.A.HookTypePrimary!))
            if (HookTaxonomy.Hooks.FirstOrDefault(l => l.Slug == g.Key) is { } l)
                yield return (StyleEntryKind.Hook, l.Slug, l.Vi, l.Definition, g.ToList());
        foreach (var g in members.Where(m => m.A.Format is { } f && f != HookTaxonomy.Other).GroupBy(m => m.A.Format!))
            if (HookTaxonomy.Formats.FirstOrDefault(l => l.Slug == g.Key) is { } l)
                yield return (StyleEntryKind.Format, l.Slug, l.Vi, l.Definition, g.ToList());

        var a = analysisOptions.Value;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var g in members.Where(m => m.Pacing is not null).GroupBy(m => m.Pacing!.Value))
            yield return g.Key switch
            {
                Pacing.Slow => (StyleEntryKind.Pacing, "slow", "Nhịp chậm",
                    $"Fewer than {a.PacingSlowBelow.ToString(inv)} scene cuts per second: long takes, few edits.", g.ToList()),
                Pacing.Fast => (StyleEntryKind.Pacing, "fast", "Nhịp nhanh",
                    $"At least {a.PacingFastFrom.ToString(inv)} scene cuts per second: quick cuts every 2-3 seconds or faster.", g.ToList()),
                _ => (StyleEntryKind.Pacing, "medium", "Nhịp vừa",
                    $"Between {a.PacingSlowBelow.ToString(inv)} and {a.PacingFastFrom.ToString(inv)} scene cuts per second.", g.ToList()),
            };
    }

    /// <summary>Nhúng + gom cụm câu hook → ghi hook_embedding, thay cụm của tuần. Trả (số cụm, số điểm).</summary>
    private async Task<(int Clusters, int Points)> ClusterAsync(List<Member> members, CancellationToken ct)
    {
        var o = options.Value;
        // Văn bản đem nhúng = câu hook + khuôn câu (khuôn giúp gom các câu cùng cấu trúc dù khác chủ đề)
        var items = members.Where(m => !string.IsNullOrWhiteSpace(m.A.HookText))
            .Select(m => (m.A.VideoId, Text: string.Join(" | ", new[] { m.A.HookText, m.A.HookTemplate }.Where(t => !string.IsNullOrWhiteSpace(t)))))
            .ToList();
        if (items.Count < o.MinClusterSize) return (0, 0);   // quá ít câu → HDBSCAN không gom được gì có nghĩa

        var r = await clusterer.ClusterAsync(items, ct);
        var byId = members.ToDictionary(m => m.A.VideoId);

        var ids = r.Points.Select(p => p.VideoId).ToList();
        // Thay vector cũ của chính các video này (cùng model) bằng vector mới
        await db.HookEmbeddings.Where(e => e.Model == r.Model && ids.Contains(e.VideoId)).ExecuteDeleteAsync(ct);
        db.HookEmbeddings.AddRange(r.Points.Select(p => new HookEmbedding { VideoId = p.VideoId, Model = r.Model, Embedding = new Vector(p.Embedding) }));

        // Cụm gắn với tuần chấm điểm mới nhất; dựng lại trong tuần → thay cụm cũ của tuần đó
        var week = await db.VideoScores.MaxAsync(s => (DateOnly?)s.Week, ct) ?? Monday(clock.GetUtcNow());
        await db.HookClusters.Where(c => c.Week == week).ExecuteDeleteAsync(ct);   // member xóa theo (FK cascade)
        foreach (var g in r.Points.GroupBy(p => p.Cluster))
        {
            var ms = g.Select(p => byId.GetValueOrDefault(p.VideoId)).OfType<Member>().ToList();
            var info = r.Clusters.FirstOrDefault(c => c.Cluster == g.Key);
            var medoid = info is null ? null : byId.GetValueOrDefault(info.MedoidVideoId);
            var scored = ms.Where(m => m.Score is not null).ToList();
            db.HookClusters.Add(new HookCluster
            {
                Week = week,
                // Tên cụm = kiểu hook gặp nhiều nhất trong cụm; câu mô tả = câu của medoid (điểm "giữa" cụm nhất)
                Label = g.Key < 0 ? NoiseLabel
                    : ms.Select(m => m.A.HookTypePrimary).OfType<string>().GroupBy(h => h)
                        .OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault(),
                Description = medoid?.A.HookText,
                Template = medoid?.A.HookTemplate,
                Size = g.Count(),
                TrendScore = scored.Count == 0 ? null : Math.Round(scored.Average(m => m.Score!.Value), 3),
                Members = g.Select(p => new HookClusterMember { VideoId = p.VideoId, UmapX = p.X, UmapY = p.Y }).ToList(),
            });
        }
        await db.SaveChangesAsync(ct);
        return (r.Clusters.Count, r.Points.Count);
    }

    /// <summary>"original sound - ..." / "Originalton" / "son original"... = tiếng gốc của creator, không phải bài nhạc.</summary>
    public static bool IsOriginalTitle(string? title) =>
        title is not null && (title.StartsWith("original sound", StringComparison.OrdinalIgnoreCase)
                              || title.StartsWith("som original", StringComparison.OrdinalIgnoreCase)
                              || title.StartsWith("sonido original", StringComparison.OrdinalIgnoreCase)
                              || title.StartsWith("son original", StringComparison.OrdinalIgnoreCase)
                              || title.StartsWith("Originalton", StringComparison.OrdinalIgnoreCase));

    /// <summary>Thứ 2 của tuần (UTC) — chỉ dùng khi chưa có tuần chấm điểm nào.</summary>
    private static DateOnly Monday(DateTimeOffset now)
    {
        var d = DateOnly.FromDateTime(now.UtcDateTime);
        return d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
    }

    /// <summary>SHA-256 rút gọn 16 ký tự hex: đủ để phân biệt bộ ví dụ, ngắn để lưu.</summary>
    private static string Fingerprint(string s) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..16];
}
