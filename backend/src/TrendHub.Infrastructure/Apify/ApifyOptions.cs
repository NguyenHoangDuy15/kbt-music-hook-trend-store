namespace TrendHub.Infrastructure.Apify;

/// <summary>Cấu hình "Apify" trong appsettings.json. Token KHÔNG để ở đây mà ở user-secrets / biến môi trường.</summary>
public sealed class ApifyOptions
{
    public const string Section = "Apify";

    public string BaseUrl { get; set; } = "https://api.apify.com/v2/";
    /// <summary>Personal API token. Local: user-secrets "Apify:Token". Server: biến môi trường Apify__Token.</summary>
    public string? Token { get; set; }
    /// <summary>Chờ tối đa bao lâu cho 1 run (phút) trước khi bỏ cuộc.</summary>
    public int RunTimeoutMinutes { get; set; } = 20;

    public SoundActorOptions SoundActor { get; set; } = new();
    public VideoActorOptions VideoActor { get; set; } = new();
    public HashtagActorOptions HashtagActor { get; set; } = new();
}

/// <summary>
/// Cấu hình actor hashtag trend (mặc định khadinakbar/tiktok-trending-hashtags-scraper).
/// Chạy ĐẦU chuỗi hằng tuần: hashtag trend → seed → job video tìm theo seed.
/// </summary>
public sealed class HashtagActorOptions
{
    public string ActorId { get; set; } = "khadinakbar~tiktok-trending-hashtags-scraper";
    /// <summary>Giá gói FREE: $0.002 / hashtag = $2 / 1,000 (tab Pricing).</summary>
    public decimal PricePer1000Usd { get; set; } = 2.00m;
    public decimal StartFeeUsd { get; set; } = 0.01m;
    /// <summary>Trần chi phí tối thiểu gửi cho Apify (tránh run bị cắt khi ước tính quá sát).</summary>
    public decimal MinChargeCapUsd { get; set; } = 0.10m;
    public string Country { get; set; } = "US";
    /// <summary>Khung thời gian trend: 7 | 30 | 90 ngày.</summary>
    public int PeriodDays { get; set; } = 7;
    /// <summary>Số hashtag lấy mỗi tuần. Planner chỉ dùng VideoActor.KeywordSeeds (20) cái tốt nhất.</summary>
    public int MaxHashtags { get; set; } = 30;
    /// <summary>
    /// Đã lấy thành công trong vòng N giờ thì BỎ QUA (không tốn tiền): bảng 7 ngày gần như không đổi
    /// trong vài ngày, và chạy lại chuỗi (vd kiểm tra, bấm tay) không nên trả tiền hashtag lần 2.
    /// </summary>
    public double RefreshMinHours { get; set; } = 144;   // 6 ngày
}

/// <summary>
/// Cấu hình actor video (mặc định nextgensda/tiktok-scraper). Đây là số TỐI ĐA xin actor
/// (maxItems ≈ 3,110 dòng); actor thường trả ít hơn nhiều. Lần chạy thật 11/12/2026: 844 dòng, $0.15:
///   từ khóa 20 seed → 285 video (đều trong 7 ngày) · nhạc hot 10 bài → 551 (chỉ 71 trong 14 ngày) ·
///   feed For You → 8. Xem docs/guide/04-video.md mục "Kết quả chạy thật".
/// Hashtag feed KHÔNG dùng mặc định: actor trả "top mọi thời đại" của hashtag (video 2020–2025),
/// chỉ hashtag theo mùa/sự kiện mới có video mới → đặt vào <see cref="SeasonalHashtags"/> khi cần.
/// </summary>
public sealed class VideoActorOptions
{
    /// <summary>
    /// Công tắc lấy video (tốn tiền Apify). false → chuỗi hằng tuần chỉ chạy hashtag → nhạc → 150 nhạc hot,
    /// nút "Lấy thêm video" bị khóa, job video tự từ chối. TẮT từ 12/12/2026 để tập trung nhạc + hashtag.
    /// Bật lại: appsettings "Apify:VideoActor:Enabled": true hoặc biến môi trường Apify__VideoActor__Enabled=true.
    /// </summary>
    public bool Enabled { get; set; } = true;
    public string ActorId { get; set; } = "nextgensda~tiktok-scraper";
    /// <summary>Giá 1 dòng video (tab Pricing): $0.18 / 1,000.</summary>
    public decimal PricePer1000Usd { get; set; } = 0.18m;
    /// <summary>Phí khởi chạy + làm tròn cho mỗi run.</summary>
    public decimal StartFeeUsd { get; set; } = 0.01m;
    /// <summary>Apify từ chối maxTotalChargeUsd thấp hơn mức này với actor này (lỗi thật khi chạy mẫu).</summary>
    public decimal MinChargeCapUsd { get; set; } = 0.50m;
    public string Region { get; set; } = "US";
    /// <summary>Bộ lọc ngày của TikTok — CHỈ áp cho tìm từ khóa (feed/sound/hashtag không lọc).</summary>
    public int PostedWithinDays { get; set; } = 7;
    /// <summary>Lọc lại trong code cho MỌI kênh: video cũ hơn số ngày này không vào core (raw vẫn giữ).</summary>
    public int KeepMaxAgeDays { get; set; } = 14;
    /// <summary>"relevance" | "likes" | "latest" (actor không có "popular").</summary>
    public string SortBy { get; set; } = "likes";
    /// <summary>Số truy vấn phụ mỗi từ khóa (theo hashtag hay đi kèm) → giúp đạt đủ ItemsPerSearch.</summary>
    public int SearchVariants { get; set; } = 1;

    /// <summary>Số seed từ khóa/hashtag mỗi tuần. 30 từ 11/12/2026 (20 seed chỉ ra 285 video, ~14/seed).</summary>
    public int KeywordSeeds { get; set; } = 30;
    public int ItemsPerSearch { get; set; } = 80;
    /// <summary>Feed For You US. TẮT (0) từ 11/12/2026: xin 600 chỉ ra 8 video.</summary>
    public int FeedItems { get; set; } = 0;
    public int HotSounds { get; set; } = 10;
    public int ItemsPerSound { get; set; } = 90;
    /// <summary>Hashtag theo mùa/sự kiện (vd "christmas"). Mặc định TRỐNG — xem ghi chú class.</summary>
    public string[] SeasonalHashtags { get; set; } = [];

    /// <summary>
    /// Chờ run video tối đa bao lâu (phút). Run ~3,100 video mất hơn 20 phút (lần chạy thật 11/12/2026),
    /// nên KHÔNG dùng RunTimeoutMinutes chung (20) như actor nhạc/hashtag.
    /// </summary>
    public int RunTimeoutMinutes { get; set; } = 90;

    /// <summary>Nút "Lấy thêm video" (Bước 5): số video cho 1 seed.</summary>
    public int ManualItems { get; set; } = 100;
}

/// <summary>Cấu hình actor nhạc (mặc định khadinakbar/tiktok-sound-scraper).</summary>
public sealed class SoundActorOptions
{
    /// <summary>Dạng "username~actor-name" (dấu ~ chứ không phải /).</summary>
    public string ActorId { get; set; } = "khadinakbar~tiktok-sound-scraper";
    /// <summary>Giá niêm yết USD / 1,000 dòng (kiểm tra lại ở tab Pricing của actor).</summary>
    public decimal PricePer1000Usd { get; set; } = 3.00m;
    /// <summary>Số dòng dự kiến khi lấy đủ Top 50 + Viral 50.</summary>
    public int ExpectedRowsFull { get; set; } = 100;
    /// <summary>Số dòng dự kiến khi chỉ lấy bài mới (ước lượng thận trọng).</summary>
    public int ExpectedRowsOnlyNew { get; set; } = 30;
    /// <summary>
    /// Các chart cần lấy. Mặc định để TRỐNG: binder cấu hình của .NET NỐI mảng trong appsettings
    /// vào giá trị khởi tạo, chứ không thay thế (["top50","viral50"] + appsettings → 4 phần tử trùng,
    /// Apify trả 400). Dùng <see cref="EffectiveCharts"/> khi gửi đi.
    /// </summary>
    public string[] Charts { get; set; } = [];
    public static readonly string[] DefaultCharts = ["top50", "viral50"];
    /// <summary>Charts đã bỏ trùng; nếu cấu hình không có thì dùng <see cref="DefaultCharts"/>.</summary>
    public string[] EffectiveCharts => Charts.Length == 0 ? DefaultCharts : Charts.Distinct().ToArray();
    public string Region { get; set; } = "US";
}
