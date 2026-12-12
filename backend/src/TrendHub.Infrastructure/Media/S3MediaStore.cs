using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using TrendHub.Application.Media;

// Phích cắm IMediaStore. Mọi file của hệ thống (ảnh bìa, MP4, khung hình) đi qua đây.
// Đổi nơi lưu (RustFS → Cloudflare R2 → AWS S3) chỉ cần đổi S3:ServiceUrl + khóa, không sửa code.
namespace TrendHub.Infrastructure.Media;

/// <summary>Cấu hình S3. Khóa nằm trong user-secrets (S3:AccessKey, S3:SecretKey), KHÔNG để trong appsettings.</summary>
public sealed class S3Options
{
    public const string Section = "S3";
    public string ServiceUrl { get; set; } = "http://localhost:9000";
    public string Bucket { get; set; } = "trendhub-media";
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
}

/// <summary>IMediaStore dùng AWS SDK — chạy được với mọi dịch vụ nói "S3 API" (RustFS, Cloudflare R2, AWS S3).</summary>
public sealed class S3MediaStore : IMediaStore, IDisposable
{
    private readonly AmazonS3Client _s3;
    private readonly string _bucket;

    public S3MediaStore(IOptions<S3Options> options)
    {
        var o = options.Value;
        if (string.IsNullOrEmpty(o.AccessKey) || string.IsNullOrEmpty(o.SecretKey))
            throw new InvalidOperationException("Thiếu S3:AccessKey / S3:SecretKey. Chạy scripts/dev-secrets.sh");
        _bucket = o.Bucket;
        _s3 = new AmazonS3Client(new BasicAWSCredentials(o.AccessKey, o.SecretKey), new AmazonS3Config
        {
            ServiceURL = o.ServiceUrl,
            // RustFS/R2 dùng dạng http://host:9000/bucket/key (path style), không phải bucket.host
            ForcePathStyle = true,
            AuthenticationRegion = "us-east-1",
            // SDK v4 mặc định gửi checksum CRC32 kiểu mới mà nhiều dịch vụ "giống S3" chưa hỗ trợ
            // → chỉ gửi khi bắt buộc (lỗi hay gặp với MinIO/RustFS/R2).
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        });
    }

    public async Task PutAsync(string key, byte[] content, string contentType, CancellationToken ct)
    {
        using var ms = new MemoryStream(content);
        await _s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket, Key = key, InputStream = ms, ContentType = contentType,
        }, ct);
    }

    /// <summary>Trả luồng đọc file (người gọi phải Dispose); không có file → null thay vì ném lỗi.</summary>
    public async Task<StoredFile?> GetAsync(string key, CancellationToken ct)
    {
        try
        {
            var r = await _s3.GetObjectAsync(_bucket, key, ct);
            return new StoredFile(r.ResponseStream, r.Headers.ContentType ?? "application/octet-stream", r.ContentLength);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    // S3 DeleteObject với key không tồn tại vẫn trả 204 → đúng ý "không lỗi"
    public Task DeleteAsync(string key, CancellationToken ct) => _s3.DeleteObjectAsync(_bucket, key, ct);

    public void Dispose() => _s3.Dispose();
}
