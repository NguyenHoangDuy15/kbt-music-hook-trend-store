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
    public string[] Charts { get; set; } = ["top50", "viral50"];
    public string Region { get; set; } = "US";
}
