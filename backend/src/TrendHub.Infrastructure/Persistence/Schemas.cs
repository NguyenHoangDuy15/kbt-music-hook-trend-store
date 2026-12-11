namespace TrendHub.Infrastructure.Persistence;

/// <summary>3 schema Postgres, chia theo "độ tin cậy / vòng đời" của dữ liệu.</summary>
public static class Schemas
{
    /// <summary>Dữ liệu gốc từ vendor, không sửa. Giữ 90 ngày.</summary>
    public const string Raw = "raw";
    /// <summary>Thực thể đã chuẩn hóa: video, sound, seed... Nguồn sự thật.</summary>
    public const string Core = "core";
    /// <summary>Dữ liệu suy ra (điểm, phân tích, từ điển). Tính lại được.</summary>
    public const string Analytics = "analytics";
}
