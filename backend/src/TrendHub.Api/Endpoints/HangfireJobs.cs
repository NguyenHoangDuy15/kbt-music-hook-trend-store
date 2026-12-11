using Hangfire;
using Hangfire.Storage;
using Hangfire.Storage.Monitoring;

namespace TrendHub.Api.Endpoints;

/// <summary>Đọc trạng thái job Hangfire (dùng cho nút bấm và GET /api/jobs/{id}).</summary>
public static class HangfireJobs
{
    /// <summary>
    /// Có job kiểu <typeparamref name="TJob"/> đang CHỜ hoặc ĐANG CHẠY không.
    /// Vì sao cần: thời gian chờ 6h tính từ dòng ingest_run mà job ghi khi BẮT ĐẦU chạy. Bấm 2 lần liền trong
    /// vài giây đầu (job còn nằm trong hàng đợi) thì chưa có dòng đó → phải hỏi thẳng Hangfire.
    /// </summary>
    internal static bool IsPending<TJob>(JobStorage storage, Func<object?[], bool> argsMatch)
    {
        var api = storage.GetMonitoringApi();
        bool Match(Hangfire.Common.Job? job) =>
            job?.Type == typeof(TJob) && argsMatch(job.Args.ToArray());

        foreach (var queue in api.Queues())
            if (api.EnqueuedJobs(queue.Name, 0, 200).Any(j => Match(j.Value.Job))) return true;
        return api.ProcessingJobs(0, 200).Any(j => Match(j.Value.Job));
    }

    public record JobStatus(string JobId, string? State, DateTime? CreatedAt, string? Method, object? Result, string? Error);

    internal static JobStatus? Get(JobStorage storage, string id)
    {
        JobDetailsDto? d = storage.GetMonitoringApi().JobDetails(id);
        if (d is null) return null;
        // History: trạng thái MỚI NHẤT ở đầu danh sách
        var current = d.History.FirstOrDefault();
        object? result = null;
        string? error = null;
        if (current?.Data is { } data)
        {
            // Job thành công: Hangfire lưu giá trị trả về (vd SoundIngestSummary) dạng JSON trong "Result"
            if (data.TryGetValue("Result", out var json) && !string.IsNullOrEmpty(json))
            {
                // Hangfire lưu kèm "$type" (tên class .NET) để tự đọc lại → bỏ đi, frontend không cần
                var node = System.Text.Json.Nodes.JsonNode.Parse(json);
                if (node is System.Text.Json.Nodes.JsonObject obj) obj.Remove("$type");
                result = node;
            }
            if (data.TryGetValue("ExceptionMessage", out var msg)) error = msg;
        }
        return new JobStatus(id, current?.StateName, d.CreatedAt, d.Job?.Method.Name, result, error);
    }
}
