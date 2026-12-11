using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using TrendHub.Domain;
using TrendHub.Domain.Analytics;
using TrendHub.Domain.Core;
using TrendHub.Domain.Raw;
using TrendHub.Tests.Support;

namespace TrendHub.Tests.Persistence;

/// <summary>
/// Test tích hợp: Postgres SẠCH (cùng image với docker-compose) → áp toàn bộ migration (trong PostgresFixture)
/// → ghi/đọc thử. Chứng minh: "DB mới tinh nào cũng dựng được schema chỉ từ migration".
/// </summary>
[Collection("db")]
public sealed class MigrationTests(PostgresFixture pg) : IAsyncLifetime
{
    public Task InitializeAsync() => pg.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Migrations_apply_on_empty_database_and_roundtrip_works()
    {
        await using (var db = pg.NewContext())
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        var now = DateTimeOffset.UtcNow;
        await using (var db = pg.NewContext())
        {
            db.IngestRuns.Add(new IngestRun { Source = "apify", Actor = "test", Trigger = IngestTrigger.Manual,
                StartedAt = now, Status = IngestStatus.Succeeded, CostUsd = 0.000180m });
            db.Sounds.Add(new Sound { MusicId = "m1", Title = "Espresso", FirstSeen = now, LastSeen = now });
            db.Videos.Add(new Video
            {
                VideoId = "v1", Url = "https://www.tiktok.com/@a/video/v1", MusicId = "m1",
                UsConfidence = UsConfidence.Medium, FirstSeenAt = now, LastSeenAt = now,
                Hashtags = [new VideoHashtag { VideoId = "v1", Tag = "skincare" }],
                Snapshots = [new VideoSnapshot { VideoId = "v1", ObservedAt = now, Plays = 1000, RunId = 0 }],
            });
            db.Videos.Add(new Video { VideoId = "v2", Url = "u2", FirstSeenAt = now, LastSeenAt = now });
            await db.SaveChangesAsync();

            db.HookEmbeddings.Add(new HookEmbedding { VideoId = "v1", Model = "t", Embedding = Vec(1f, 0f) });
            db.HookEmbeddings.Add(new HookEmbedding { VideoId = "v2", Model = "t", Embedding = Vec(0f, 1f) });
            await db.SaveChangesAsync();
        }

        await using (var db = pg.NewContext())
        {
            var v = await db.Videos.Include(x => x.Hashtags).Include(x => x.Snapshots).SingleAsync(x => x.VideoId == "v1");
            Assert.Equal("skincare", v.Hashtags.Single().Tag);
            Assert.Equal(1000, v.Snapshots.Single().Plays);
            Assert.Equal(0.000180m, (await db.IngestRuns.SingleAsync()).CostUsd);

            // pgvector: hook gần nhất với vector (0.9, 0.1) phải là v1.
            // LƯU Ý: gán vector vào BIẾN trước → EF gửi dạng tham số ($1).
            // Nếu viết thẳng Vec(...) trong lambda, EF chèn literal [0.9,...] vào SQL → lỗi cú pháp 42601.
            var query = Vec(0.9f, 0.1f);
            var nearest = await db.HookEmbeddings
                .OrderBy(e => e.Embedding.CosineDistance(query))
                .Select(e => e.VideoId).FirstAsync();
            Assert.Equal("v1", nearest);

            // enum lưu dạng chuỗi
            var stored = await db.Database.SqlQueryRaw<string>(
                "select us_confidence as \"Value\" from core.video where video_id = 'v1'").SingleAsync();
            Assert.Equal("Medium", stored);
        }
    }

    /// <summary>Vector 384 chiều, chỉ 2 chiều đầu khác 0.</summary>
    private static Vector Vec(float a, float b)
    {
        var arr = new float[384];
        arr[0] = a; arr[1] = b;
        return new Vector(arr);
    }
}
