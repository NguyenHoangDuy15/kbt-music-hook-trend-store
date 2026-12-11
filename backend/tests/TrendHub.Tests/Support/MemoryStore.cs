using System.Collections.Concurrent;
using TrendHub.Application.Media;

namespace TrendHub.Tests.Support;

/// <summary>Kho S3 giả trong bộ nhớ: test không cần RustFS.</summary>
public sealed class MemoryStore : IMediaStore
{
    public readonly ConcurrentDictionary<string, (byte[] Bytes, string Type)> Files = new();

    public Task PutAsync(string key, byte[] content, string contentType, CancellationToken ct)
    {
        Files[key] = (content, contentType);
        return Task.CompletedTask;
    }

    public Task<StoredFile?> GetAsync(string key, CancellationToken ct) => Task.FromResult(
        Files.TryGetValue(key, out var f) ? new StoredFile(new MemoryStream(f.Bytes), f.Type, f.Bytes.Length) : null);

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        Files.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}
