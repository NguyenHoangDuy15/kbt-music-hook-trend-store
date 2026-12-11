using TrendHub.Domain;

namespace TrendHub.Application.Dictionary;

/// <summary>1 video ví dụ gửi cho AI viết mục từ điển (chỉ chữ, không ảnh → rẻ).</summary>
public sealed record EntryExample(
    string VideoId, string? HookText, string? HookTemplate, string? OnScreenText, string? Caption,
    string? HookType, string? Format, string? Pacing, string? Emotion, long Plays);

/// <summary>
/// "Đề bài" cho 1 mục từ điển: một nhóm video cùng kiểu hook / cùng format / cùng nhịp.
/// Label/Definition lấy từ bộ nhãn (HookTaxonomy) để AI không đặt tên lệch nghĩa.
/// </summary>
public sealed record EntryBrief(
    StyleEntryKind Kind, string Slug, string Label, string LabelVi, string Definition,
    int VideoCount, int TotalVideos, IReadOnlyList<EntryExample> Examples);

/// <summary>Phần chữ AI viết cho 1 mục: tên, định nghĩa, câu mẫu có chỗ trống [..], nên / không nên.</summary>
public sealed record EntryText(
    string NameVi, string DefinitionVi, string? Template, string[] Do, string[] Dont,
    long InputTokens = 0, long OutputTokens = 0, decimal CostUsd = 0);

/// <summary>
/// "Ổ cắm" AI viết từ điển (giống IHookAnalyzer ở Bước 7). Chưa cắm / thiếu key → IsReady = false:
/// từ điển vẫn dựng được với định nghĩa có sẵn của bộ nhãn, chỉ thiếu câu chữ hay.
/// </summary>
public interface IDictionaryWriter
{
    string Name { get; }
    string Model { get; }
    bool IsReady { get; }
    string? NotReadyReason { get; }
    decimal EstimatedUsdPerEntry { get; }
    Task<EntryText> WriteAsync(EntryBrief brief, CancellationToken ct);
}

public sealed class NoDictionaryWriter : IDictionaryWriter
{
    public string Name => "none";
    public string Model => "none";
    public bool IsReady => false;
    public string? NotReadyReason => null;
    public decimal EstimatedUsdPerEntry => 0;
    public Task<EntryText> WriteAsync(EntryBrief brief, CancellationToken ct) =>
        throw new InvalidOperationException("Chưa gắn AI viết từ điển (Dictionary:Writer = \"none\").");
}

/// <summary>1 điểm trên bản đồ hook: vector nhúng + tọa độ 2D + số cụm (-1 = không thuộc cụm nào).</summary>
public sealed record ClusterPoint(string VideoId, float[] Embedding, float X, float Y, int Cluster);
public sealed record ClusterInfo(int Cluster, int Size, string MedoidVideoId);
public sealed record ClusterResult(string Model, IReadOnlyList<ClusterPoint> Points, IReadOnlyList<ClusterInfo> Clusters);

/// <summary>Nhúng câu hook + gom cụm (bản thật: analysis/cluster.py chạy bằng uv, miễn phí trên máy).</summary>
public interface IHookClusterer
{
    Task<ClusterResult> ClusterAsync(IReadOnlyList<(string VideoId, string Text)> items, CancellationToken ct);
}
