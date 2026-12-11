using Pgvector;

namespace TrendHub.Domain.Analytics;

// Schema: analytics — dữ liệu SUY RA từ core (điểm số, phân tích hook, từ điển).
// Xóa sạch schema này rồi tính lại được từ core + raw.

/// <summary>Danh sách 150 bài hot của một tuần — sản phẩm giao cho người làm video.</summary>
public class WeeklyHotSound
{
    public DateOnly Week { get; set; }                   // ngày thứ 2 của tuần
    public int Rank { get; set; }
    public required string MusicId { get; set; }
    public double SoundScore { get; set; }
    public string[] Sources { get; set; } = [];          // vd ["top50","video_usage"]
    public int? BestChartRank { get; set; }
    public int UsVideoCount { get; set; }
    public bool? IsCommerceMusic { get; set; }
}

/// <summary>Kết quả Claude phân tích hook/style của 1 video.</summary>
public class VideoAnalysis
{
    public long Id { get; set; }
    public required string VideoId { get; set; }
    public AnalysisDepth Depth { get; set; }
    public required string Model { get; set; }           // vd "claude-haiku-5-5"
    public required string PromptVersion { get; set; }   // đổi taxonomy → tăng version → chạy lại
    public string? HookTypePrimary { get; set; }         // để text (không enum) vì taxonomy sẽ tiến hóa
    public string[] HookTypesSecondary { get; set; } = [];
    public string? HookText { get; set; }
    public string? HookTemplate { get; set; }
    public string? HookModality { get; set; }
    public string? Format { get; set; }
    public string? ShotScale { get; set; }
    public string? Pov { get; set; }
    public string? MusicRole { get; set; }
    public string? Emotion { get; set; }
    public string? CtaType { get; set; }
    public string? ProductCategory { get; set; }
    public string? OnScreenText { get; set; }
    public string? Transcript03s { get; set; }
    public double? CutsPerSec { get; set; }
    public double? SpeechRatio { get; set; }
    public double? Confidence { get; set; }
    public string? RawJson { get; set; }                 // jsonb: nguyên văn JSON Claude trả
    public DateTimeOffset AnalyzedAt { get; set; }
}

/// <summary>Vector nhúng của câu hook → tìm "hook giống nhau" bằng pgvector.</summary>
public class HookEmbedding
{
    public required string VideoId { get; set; }
    public required string Model { get; set; }           // vd "bge-small-en-v1.5"
    public required Vector Embedding { get; set; }       // vector(384)
}

/// <summary>Một cụm hook (kết quả UMAP + HDBSCAN hằng tuần).</summary>
public class HookCluster
{
    public long Id { get; set; }
    public DateOnly Week { get; set; }
    public string? Label { get; set; }
    public string? Description { get; set; }
    public string? Template { get; set; }
    public int Size { get; set; }
    public double? TrendScore { get; set; }
    public List<HookClusterMember> Members { get; set; } = [];
}

public class HookClusterMember
{
    public long ClusterId { get; set; }
    public required string VideoId { get; set; }
    public float? UmapX { get; set; }                    // tọa độ 2D để vẽ "bản đồ hook"
    public float? UmapY { get; set; }
}

/// <summary>Một mục của từ điển style/hook.</summary>
public class StyleDictionaryEntry
{
    public long Id { get; set; }
    public StyleEntryKind Kind { get; set; }
    public required string Slug { get; set; }            // vd "pov-relatable"
    public required string Name { get; set; }
    public string? DefinitionVi { get; set; }
    public string? Template { get; set; }                // "POV: bạn vừa [tình huống]..."
    public string[] DoList { get; set; } = [];
    public string[] DontList { get; set; } = [];
    public string[] ExampleVideoIds { get; set; } = [];
    public string[] SuggestedMusicIds { get; set; } = [];
    public double? TrendScore { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
