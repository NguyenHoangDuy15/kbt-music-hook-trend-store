using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrendHub.Infrastructure.Apify;

namespace TrendHub.Tests.Apify;

/// <summary>
/// Test ApifyClient KHÔNG cần mạng/token thật: thay HttpClient bằng handler giả, ghi lại request gửi đi
/// và trả response dựng sẵn theo đúng định dạng tài liệu Apify API v2.
/// </summary>
public sealed class ApifyClientTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Auth, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content is null ? null : await r.Content.ReadAsStringAsync(ct);
            Calls.Add((r.Method, r.RequestUri!.PathAndQuery, r.Headers.Authorization?.ToString(), body));
            return respond(r);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static ApifyClient Client(FakeHandler h, string? token = "apify_api_TEST") =>
        new(new HttpClient(h) { BaseAddress = new Uri("https://api.apify.com/v2/") },
            Options.Create(new ApifyOptions { Token = token, RunTimeoutMinutes = 1 }),
            NullLogger<ApifyClient>.Instance);

    [Fact]
    public async Task Start_run_posts_to_actor_with_tilde_bearer_token_and_charge_cap()
    {
        var h = new FakeHandler(_ => Json("""{"data":{"id":"RUN1","status":"READY","defaultDatasetId":"DS1"}}""", HttpStatusCode.Created));
        var run = await Client(h).StartRunAsync("khadinakbar~tiktok-sound-scraper", new { region = "US" }, 0.45m, 120, default);

        Assert.Equal("RUN1", run.Id);
        var call = Assert.Single(h.Calls);
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal("/v2/actors/khadinakbar~tiktok-sound-scraper/runs?maxTotalChargeUsd=0.45&maxItems=120", call.Url);
        Assert.Equal("Bearer apify_api_TEST", call.Auth);          // token ở header, không ở URL
        Assert.Contains("\"region\":\"US\"", call.Body);
    }

    [Fact]
    public async Task Wait_polls_until_terminal_then_rereads_final_cost()
    {
        var n = 0;
        var h = new FakeHandler(_ => ++n switch
        {
            1 => Json("""{"data":{"id":"RUN1","status":"RUNNING"}}"""),
            2 => Json("""{"data":{"id":"RUN1","status":"SUCCEEDED","defaultDatasetId":"DS1","usageTotalUsd":0.29}}"""),
            _ => Json("""{"data":{"id":"RUN1","status":"SUCCEEDED","defaultDatasetId":"DS1","usageTotalUsd":0.3012}}"""),
        });
        var run = await Client(h).WaitForFinishAsync("RUN1", default, settleDelay: TimeSpan.Zero);

        Assert.Equal("SUCCEEDED", run.Status);
        Assert.Equal(0.3012m, run.UsageTotalUsd);                  // lấy số ở lần đọc cuối (đã ổn định)
        Assert.Equal(3, h.Calls.Count);
        Assert.All(h.Calls, c => Assert.StartsWith("/v2/actor-runs/RUN1", c.Url));
    }

    [Fact]
    public async Task Dataset_items_are_paged()
    {
        var h = new FakeHandler(r => Json(r.RequestUri!.Query.Contains("offset=0")
            ? "[" + string.Join(',', Enumerable.Range(0, 1000).Select(i => $"{{\"i\":{i}}}")) + "]"
            : """[{"i":1000},{"i":1001}]"""));
        var items = await Client(h).GetDatasetItemsAsync("DS1", default);

        Assert.Equal(1002, items.Count);
        Assert.Equal(2, h.Calls.Count);
        Assert.Contains("clean=true", h.Calls[0].Url);
    }

    [Fact]
    public async Task Helpful_errors_for_missing_token_and_401_and_402()
    {
        var noToken = await Assert.ThrowsAsync<ApifyException>(() =>
            Client(new FakeHandler(_ => Json("{}")), token: null).GetMonthlyUsageAsync(default));
        Assert.Contains("user-secrets", noToken.Message);

        var e401 = await Assert.ThrowsAsync<ApifyException>(() =>
            Client(new FakeHandler(_ => Json("""{"error":{}}""", HttpStatusCode.Unauthorized))).GetMonthlyUsageAsync(default));
        Assert.Contains("token sai", e401.Message);

        var e402 = await Assert.ThrowsAsync<ApifyException>(() =>
            Client(new FakeHandler(_ => Json("""{"error":{}}""", HttpStatusCode.PaymentRequired))).GetMonthlyUsageAsync(default));
        Assert.Contains("hết hạn mức", e402.Message);
    }

    [Fact]
    public async Task Reads_monthly_usage()
    {
        var h = new FakeHandler(_ => Json("""
            {"data":{"monthlyUsageCycle":{"startAt":"2026-12-01T00:00:00.000Z","endAt":"2026-12-31T23:59:59.999Z"},
                     "limits":{"maxMonthlyUsageUsd":5},"current":{"monthlyUsageUsd":1.234}}}
            """));
        var u = await Client(h).GetMonthlyUsageAsync(default);
        Assert.Equal(1.234m, u.MonthlyUsageUsd);
        Assert.Equal(5m, u.MaxMonthlyUsageUsd);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), u.CycleStart);
    }
}
