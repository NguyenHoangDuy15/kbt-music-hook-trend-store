namespace TrendHub.Infrastructure.Dictionary;

/// <summary>Cấu hình Bước 8 (section "Dictionary"). Key Claude dùng chung Anthropic:ApiKey.</summary>
public sealed class DictionaryOptions
{
    public const string Section = "Dictionary";

    // --- Dựng mục ---
    /// <summary>Một kiểu hook/format/nhịp cần ít nhất bao nhiêu video mới thành 1 mục (✅ Bước 8: mỗi mục ≥ 3 ví dụ).</summary>
    public int MinExamples { get; set; } = 3;
    /// <summary>Số video ví dụ gửi AI để viết mục (chỉ chữ, không ảnh).</summary>
    public int ExamplesPerEntry { get; set; } = 10;
    /// <summary>Số video ví dụ hiện trên web / file xuất.</summary>
    public int ShowExamples { get; set; } = 6;
    /// <summary>Số bài nhạc gợi ý mỗi mục.</summary>
    public int SuggestedSounds { get; set; } = 5;

    // --- AI viết chữ ---
    /// <summary>"claude" hoặc "none" (không gọi AI: dùng định nghĩa có sẵn của bộ nhãn).</summary>
    public string Writer { get; set; } = "none";
    /// <summary>Sonnet 5.5: viết tiếng Việt tự nhiên hơn Haiku; chỉ ~20 mục/tuần nên vẫn rẻ.</summary>
    public string Model { get; set; } = "claude-sonnet-5-5";
    public string Effort { get; set; } = "low";
    public int MaxTokens { get; set; } = 4096;
    /// <summary>Giá Sonnet 5.5 (USD / 1 triệu token). Đổi model thì đổi giá.</summary>
    public decimal InputUsdPerMTok { get; set; } = 2m;
    public decimal OutputUsdPerMTok { get; set; } = 10m;
    public decimal CacheReadUsdPerMTok { get; set; } = 0.10m;
    /// <summary>Ước tính 1 mục (~2.500 token vào, ~600 ra) để nút bấm báo trước.</summary>
    public decimal EstimatedUsdPerEntry { get; set; } = 0.012m;

    // --- Gom cụm (Python) ---
    /// <summary>Đường dẫn uv. Không thấy trên PATH → thử ~/.local/bin/uv.</summary>
    public string UvPath { get; set; } = "uv";
    /// <summary>Thư mục chứa cluster.py. Trống → tự tìm thư mục "analysis" từ chỗ đang chạy đi lên.</summary>
    public string? AnalysisDir { get; set; }
    /// <summary>Model nhúng chạy trên máy (384 chiều, khớp cột vector(384)).</summary>
    public string EmbedModel { get; set; } = "BAAI/bge-small-en-v1.5";
    public int MinClusterSize { get; set; } = 3;
    public int ClusterTimeoutSeconds { get; set; } = 600;
}
