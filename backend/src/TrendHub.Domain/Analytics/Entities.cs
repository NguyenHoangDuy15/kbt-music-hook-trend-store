using Pgvector;

namespace TrendHub.Domain.Analytics;

// Schema: analytics — dữ liệu SUY RA từ core (điểm số, phân tích hook, từ điển).
// Xóa sạch schema này rồi tính lại được từ core + raw.

/// <summary>
/// Điểm của 1 video trong 1 tuần (Bước 5). ScoreJob XÓA rồi TÍNH LẠI cả tuần mỗi lần chạy.
/// Dùng bảng thường thay vì materialized view: role app (trendhub_app) không REFRESH được view
/// do owner sở hữu, và bảng giữ được lịch sử từng tuần.
/// </summary>
public class VideoScoreWeekly
{
    public DateOnly Week { get; set; }                   // thứ 2 của tuần (giờ New York)
    public required string VideoId { get; set; }
    public DateTimeOffset ObservedAt { get; set; }       // snapshot mới nhất trong tuần dùng để tính
    public long Plays { get; set; }
    public long Likes { get; set; }
    public long Comments { get; set; }
    public long Shares { get; set; }
    public long Saves { get; set; }
    public double AgeHours { get; set; }                 // tuổi video lúc chụp snapshot (giờ)
    /// <summary>View/giờ. Có snapshot cũ cách ≥ 12h → Δplays/Δgiờ (tốc độ HIỆN TẠI); không có → plays/tuổi.</summary>
    public double Velocity { get; set; }
    public bool VelocityFromDelta { get; set; }
    /// <summary>(likes + 2·comments + 3·shares + 3·saves) / plays.</summary>
    public double Engagement { get; set; }
    /// <summary>0.6·z(ln(1+velocity)) + 0.4·z(engagement), z tính trong cùng tuần. 0 = trung bình tuần.</summary>
    public double Score { get; set; }
    /// <summary>Được xếp hạng không: KHÔNG phải quảng cáo, KHÔNG phải nội dung thương hiệu, plays &gt; 0.</summary>
    public bool Eligible { get; set; }
    /// <summary>Hạng trong tuần (1 = tốt nhất), chỉ video Eligible mới có.</summary>
    public int? Rank { get; set; }
    public DateTimeOffset ComputedAt { get; set; }
}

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
    /// <summary>Tổng view của các video dùng bài trong tuần — để phân hạng khi điểm bằng nhau.</summary>
    public long VideoPlays { get; set; }
    public bool IsNew { get; set; }                      // lần đầu vào chart (chartIsNew)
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

/// <summary>
/// Đặc trưng "đo được" của 1 video (Bước 7), tính MIỄN PHÍ trên máy: ffmpeg + Whisper. Không cần AI trả phí.
/// Là đầu vào cho IHookAnalyzer (AI nào cũng được) và tự nó đã trả lời "nhịp nhanh hay chậm, mở đầu nói gì".
/// </summary>
public class VideoMediaFeature
{
    public required string VideoId { get; set; }
    public double? DurationS { get; set; }                // độ dài thật đo bằng ffprobe
    public int CutCount { get; set; }                     // số lần chuyển cảnh cả video (ffmpeg scene score)
    public double? CutsPerSec { get; set; }
    public Pacing? Pacing { get; set; }
    public bool HasAudio { get; set; }
    /// <summary>Lời nói trong AudioSeconds giây đầu (Whisper). Null = không có tiếng / không nghe ra lời.</summary>
    public string? Transcript { get; set; }
    /// <summary>Chỉ phần lời bắt đầu trong 3 giây đầu: chính là "câu hook" nói ra.</summary>
    public string? Transcript03s { get; set; }
    /// <summary>Tỉ lệ thời gian có lời nói trong AudioSeconds giây đầu (0–1).</summary>
    public double? SpeechRatio { get; set; }
    /// <summary>Khóa S3 của các khung hình 0–3s (frames/{id}/00.jpg …), theo thứ tự thời gian.</summary>
    public string[] FrameKeys { get; set; } = [];
    public required string ExtractorVersion { get; set; }  // đổi cách cắt → tăng version → chạy lại
    public DateTimeOffset ExtractedAt { get; set; }
}

/// <summary>
/// Nhãn NGƯỜI gắn tay cho 1 video → đo AI phân loại đúng bao nhiêu % (✅ Bước 7: gắn tay 50 video).
/// Dùng chung một bộ nhãn (HookTaxonomy) với AI để so được.
/// </summary>
public class VideoLabel
{
    public required string VideoId { get; set; }
    public string? HookTypePrimary { get; set; }
    public string? Format { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset LabeledAt { get; set; }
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
    /// <summary>Số video (đã phân tích) thuộc mục này lúc dựng từ điển.</summary>
    public int VideoCount { get; set; }
    /// <summary>AI đã viết phần chữ (vd "claude-sonnet-5-5"); null = chưa có AI, dùng định nghĩa có sẵn của bộ nhãn.</summary>
    public string? WrittenBy { get; set; }
    /// <summary>"Dấu vân tay" của bộ ví dụ đã gửi AI. Lần dựng sau ví dụ không đổi → giữ chữ cũ, không gọi AI (không tốn tiền).</summary>
    public string? ExampleKey { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
