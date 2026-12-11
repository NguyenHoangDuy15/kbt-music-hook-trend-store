namespace TrendHub.Infrastructure.Analysis;

/// <summary>Cấu hình Bước 7 (section "Analysis" trong appsettings.json).</summary>
public sealed class AnalysisOptions
{
    public const string Section = "Analysis";

    // --- Tải MP4 ---
    /// <summary>Tải MP4 cho top bao nhiêu % video sạch (eligible) của tuần.</summary>
    public double TopPercent { get; set; } = 10;
    /// <summary>Trần số video tải mỗi lần chạy (~250/tuần theo PLAN).</summary>
    public int MaxDownloadsPerRun { get; set; } = 250;
    public int DownloadParallelism { get; set; } = 3;
    /// <summary>Bỏ file lớn bất thường (video TikTok 15–60s thường 1–15 MB).</summary>
    public int MaxVideoBytes { get; set; } = 60 * 1024 * 1024;
    /// <summary>MP4 + khung hình giữ bao nhiêu ngày rồi RetentionJob xóa (kết quả phân tích giữ mãi).</summary>
    public int KeepMediaDays { get; set; } = 30;

    // --- ffmpeg ---
    public string FfmpegPath { get; set; } = "ffmpeg";
    public string FfprobePath { get; set; } = "ffprobe";
    /// <summary>Lấy FrameCount khung hình đều nhau trong FrameSeconds giây đầu (6 khung / 3s = mỗi 0,5s).</summary>
    public int FrameCount { get; set; } = 6;
    public double FrameSeconds { get; set; } = 3;
    /// <summary>Khung hình thu về tối đa 504×896 (dọc 9:16) — đủ để AI đọc chữ trên màn hình.</summary>
    public int FrameWidth { get; set; } = 504;
    public int FrameHeight { get; set; } = 896;
    /// <summary>Nghe bao nhiêu giây đầu (Whisper). 5s thay vì 3s: câu hook hay nói tràn qua giây thứ 3.</summary>
    public double AudioSeconds { get; set; } = 5;
    /// <summary>Ngưỡng "điểm khác biệt cảnh" của ffmpeg (0–1) để tính là 1 lần cắt. 0,3 là mức hay dùng.</summary>
    public double SceneThreshold { get; set; } = 0.3;
    /// <summary>
    /// Nhịp: &lt; PacingSlowBelow lần cắt/giây = chậm, ≥ PacingFastFrom = nhanh.
    /// Chỉnh theo 34 video top thật (11/12/2026): 25% không cắt lần nào, trung vị 0,17, 75% ≤ 0,38 lần/giây.
    /// 0,15 ≈ dưới 1 lần cắt / 7 giây; 0,4 ≈ từ 1 lần cắt / 2,5 giây.
    /// </summary>
    public double PacingSlowBelow { get; set; } = 0.15;
    public double PacingFastFrom { get; set; } = 0.4;
    public int PrepareMaxPerRun { get; set; } = 300;
    public int PrepareParallelism { get; set; } = 2;

    // --- Whisper ---
    /// <summary>File model ggml. Thiếu → tự tải về lần đầu (~140 MB, miễn phí từ Hugging Face).</summary>
    public string WhisperModelPath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "trendhub", "ggml-base.en.bin");

    // --- AI (ổ cắm) ---
    /// <summary>Phích AI đang dùng: "none" (chưa gắn), sau này "claude" / "gemini" / ...</summary>
    public string Analyzer { get; set; } = "none";
    /// <summary>Trần số video gửi AI mỗi lần chạy (sâu + metadata) — chặn tốn tiền ngoài ý muốn.</summary>
    public int AnalyzeMaxPerRun { get; set; } = 300;
    /// <summary>Số video chỉ-metadata mỗi lần (90% còn lại). 0 = tắt phân tích metadata.</summary>
    public int MetadataMaxPerRun { get; set; } = 0;
}
