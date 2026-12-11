namespace TrendHub.Application.Media;

/// <summary>
/// Kho file (S3 API): local là RustFS trong Docker, lên server là S3/R2 — chỉ đổi cấu hình.
/// Tách interface để test không cần S3 thật.
/// </summary>
public interface IMediaStore
{
    Task PutAsync(string key, byte[] content, string contentType, CancellationToken ct);

    /// <summary>null khi key không tồn tại.</summary>
    Task<StoredFile?> GetAsync(string key, CancellationToken ct);

    /// <summary>Xóa file (RetentionJob). Key không tồn tại → không lỗi.</summary>
    Task DeleteAsync(string key, CancellationToken ct);
}

/// <summary>File đọc từ kho. Người gọi phải Dispose để đóng kết nối tới S3.</summary>
public sealed record StoredFile(Stream Content, string ContentType, long Length) : IDisposable
{
    public void Dispose() => Content.Dispose();
}
