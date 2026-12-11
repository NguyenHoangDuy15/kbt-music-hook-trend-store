using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TrendHub.Infrastructure.Apify;

/// <summary>Thông tin 1 run trả về từ Apify (bọc trong "data").</summary>
public sealed record ApifyRun(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("defaultDatasetId")] string? DefaultDatasetId,
    [property: JsonPropertyName("usageTotalUsd")] decimal? UsageTotalUsd,
    [property: JsonPropertyName("statusMessage")] string? StatusMessage)
{
    public static readonly HashSet<string> Terminal = ["SUCCEEDED", "FAILED", "TIMED-OUT", "ABORTED"];
    public bool IsTerminal => Terminal.Contains(Status);
}

public sealed record ApifyUsage(decimal MonthlyUsageUsd, decimal? MaxMonthlyUsageUsd, DateTimeOffset? CycleStart);

public sealed class ApifyException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? StatusCode { get; } = status;
}

/// <summary>
/// Client REST tối giản cho Apify API v2 — đúng 3 việc cần:
///   1) POST /actors/{user~actor}/runs          bắt đầu run (KHÔNG retry: retry = trả tiền 2 lần)
///   2) GET  /actor-runs/{runId}?waitForFinish=60 chờ run xong (long-poll tối đa 60s/lần)
///   3) GET  /datasets/{id}/items               lấy kết quả (phân trang)
/// + GET /users/me/limits để biết đã tiêu bao nhiêu trong tháng (cho BudgetGuard).
/// Token gửi qua header "Authorization: Bearer ..." (không để trên URL → không lộ trong log).
/// </summary>
public sealed class ApifyClient(HttpClient http, IOptions<ApifyOptions> options, ILogger<ApifyClient> log)
{
    private const int PageSize = 1000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool HasToken => !string.IsNullOrWhiteSpace(options.Value.Token);

    public async Task<ApifyRun> StartRunAsync(string actorId, object input, decimal? maxTotalChargeUsd,
        int? maxItems, CancellationToken ct)
    {
        var qs = new List<string>();
        if (maxTotalChargeUsd is { } cap)  // trần chi phí phía Apify: chạm là actor tự dừng
            qs.Add("maxTotalChargeUsd=" + cap.ToString(CultureInfo.InvariantCulture));
        if (maxItems is { } mi)            // actor tính tiền theo kết quả: không tính quá mi item
            qs.Add("maxItems=" + mi.ToString(CultureInfo.InvariantCulture));
        var url = $"actors/{actorId}/runs" + (qs.Count > 0 ? "?" + string.Join('&', qs) : "");

        using var req = Authorized(HttpMethod.Post, url);
        req.Content = JsonContent.Create(input, options: Json);
        log.LogInformation("Apify: bắt đầu run {Actor} (cap ${Cap})", actorId, maxTotalChargeUsd);
        var run = await SendForRunAsync(req, ct);
        log.LogInformation("Apify: run {RunId} trạng thái {Status}", run.Id, run.Status);
        return run;
    }

    /// <summary>
    /// Long-poll đến khi run kết thúc, rồi đọc lại 1 lần để có chi phí cuối cùng.
    /// <paramref name="timeout"/>: chờ tối đa bao lâu (mặc định Apify:RunTimeoutMinutes). Hết giờ chỉ là
    /// TA thôi chờ — run trên Apify vẫn chạy tiếp và vẫn tính tiền, nên phải lưu run id để nhập lại sau.
    /// </summary>
    public async Task<ApifyRun> WaitForFinishAsync(string runId, CancellationToken ct, TimeSpan? settleDelay = null,
        TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromMinutes(options.Value.RunTimeoutMinutes);
        var deadline = DateTimeOffset.UtcNow.Add(limit);
        ApifyRun run;
        do
        {
            using var req = Authorized(HttpMethod.Get, $"actor-runs/{runId}?waitForFinish=60");
            run = await SendForRunAsync(req, ct);
            if (run.IsTerminal) break;
            log.LogInformation("Apify: run {RunId} vẫn {Status}...", runId, run.Status);
        } while (DateTimeOffset.UtcNow < deadline);

        if (!run.IsTerminal)
            throw new ApifyException($"Run {runId} chưa xong sau {limit.TotalMinutes:0} phút (status {run.Status})");

        // Tài liệu Apify: chi phí ngay khi vừa xong có thể là số tạm → đợi ~10s rồi đọc lại.
        await Task.Delay(settleDelay ?? TimeSpan.FromSeconds(10), ct);
        using var final = Authorized(HttpMethod.Get, $"actor-runs/{runId}");
        return await SendForRunAsync(final, ct);
    }

    /// <summary>Đọc toàn bộ item của dataset, mỗi item giữ nguyên dạng JSON (để lưu raw).</summary>
    public async Task<List<JsonElement>> GetDatasetItemsAsync(string datasetId, CancellationToken ct)
    {
        var all = new List<JsonElement>();
        for (var offset = 0; ; offset += PageSize)
        {
            using var req = Authorized(HttpMethod.Get,
                $"datasets/{datasetId}/items?format=json&clean=true&offset={offset}&limit={PageSize}");
            using var res = await http.SendAsync(req, ct);
            await EnsureOk(res, ct);
            var page = await res.Content.ReadFromJsonAsync<List<JsonElement>>(Json, ct) ?? [];
            all.AddRange(page.Select(e => e.Clone()));
            if (page.Count < PageSize) break;
        }
        return all;
    }

    public async Task<ApifyUsage> GetMonthlyUsageAsync(CancellationToken ct)
    {
        using var req = Authorized(HttpMethod.Get, "users/me/limits");
        using var res = await http.SendAsync(req, ct);
        await EnsureOk(res, ct);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var data = doc.RootElement.GetProperty("data");
        var current = data.GetProperty("current").GetProperty("monthlyUsageUsd").GetDecimal();
        decimal? max = data.TryGetProperty("limits", out var l) && l.TryGetProperty("maxMonthlyUsageUsd", out var m)
            && m.ValueKind == JsonValueKind.Number ? m.GetDecimal() : null;
        DateTimeOffset? start = data.TryGetProperty("monthlyUsageCycle", out var c) && c.TryGetProperty("startAt", out var s)
            && s.ValueKind == JsonValueKind.String ? s.GetDateTimeOffset() : null;
        return new ApifyUsage(current, max, start);
    }

    // ---------------- helpers ----------------

    private HttpRequestMessage Authorized(HttpMethod method, string relativeUrl)
    {
        var token = options.Value.Token;
        if (string.IsNullOrWhiteSpace(token))
            throw new ApifyException("Chưa có Apify token. Chạy: dotnet user-secrets set \"Apify:Token\" \"apify_api_...\" --id trendhub-local");
        var req = new HttpRequestMessage(method, relativeUrl);
        req.Headers.Authorization = new("Bearer", token);
        return req;
    }

    private async Task<ApifyRun> SendForRunAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var res = await http.SendAsync(req, ct);
        await EnsureOk(res, ct);
        var body = await res.Content.ReadFromJsonAsync<DataEnvelope<ApifyRun>>(Json, ct);
        return body?.Data ?? throw new ApifyException("Apify trả về rỗng");
    }

    private static async Task EnsureOk(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.IsSuccessStatusCode) return;
        var text = await res.Content.ReadAsStringAsync(ct);
        var hint = res.StatusCode switch
        {
            HttpStatusCode.Unauthorized => " (token sai hoặc hết hiệu lực)",
            HttpStatusCode.PaymentRequired => " (hết hạn mức tháng của gói Free)",
            HttpStatusCode.NotFound => " (sai actorId? phải dạng user~actor-name)",
            _ => "",
        };
        throw new ApifyException($"Apify HTTP {(int)res.StatusCode}{hint}: {Truncate(text, 400)}", res.StatusCode);
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    private sealed record DataEnvelope<T>([property: JsonPropertyName("data")] T Data);
}
