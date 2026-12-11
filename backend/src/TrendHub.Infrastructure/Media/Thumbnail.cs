using SkiaSharp;

namespace TrendHub.Infrastructure.Media;

/// <summary>Thu nhỏ ảnh về JPEG (SkiaSharp đọc được JPEG/PNG/WebP/GIF; KHÔNG đọc được HEIC).</summary>
internal static class Thumbnail
{
    /// <summary>
    /// Ảnh rộng hơn <paramref name="maxWidth"/> → thu nhỏ giữ tỉ lệ; luôn ghi ra JPEG.
    /// Vì sao: ảnh gốc TikTok 70–430 KB/ảnh; bảng web chỉ cần ảnh nhỏ → ~20–30 KB, kho S3 nhẹ hơn ~10 lần.
    /// Trả null khi không đọc được (HEIC, file hỏng, không phải ảnh).
    /// </summary>
    public static byte[]? ToJpeg(byte[] source, int maxWidth, int quality)
    {
        // SKCodec.Create trả null khi không nhận ra định dạng (SKBitmap.Decode thì ném lỗi) → kiểm tra trước
        using var stream = new SKMemoryStream(source);
        using var codec = SKCodec.Create(stream);
        if (codec is null) return null;
        using var original = SKBitmap.Decode(codec);
        if (original is null || original.Width == 0 || original.Height == 0) return null;

        SKBitmap? resized = null;
        try
        {
            var bitmap = original;
            if (original.Width > maxWidth)
            {
                var height = Math.Max(1, (int)Math.Round(original.Height * (double)maxWidth / original.Width));
                // Mitchell: lọc khi thu nhỏ → ảnh không bị răng cưa
                resized = original.Resize(new SKImageInfo(maxWidth, height),
                    new SKSamplingOptions(SKCubicResampler.Mitchell));
                if (resized is null) return null;
                bitmap = resized;
            }
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
            return data?.ToArray();
        }
        finally
        {
            resized?.Dispose();
        }
    }
}
