using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TrendHub.Api.Endpoints;
using TrendHub.Api.Security;

namespace TrendHub.Tests.Api;

/// <summary>Cổng khóa API: ai được vào đâu. Chạy trên server ảo trong bộ nhớ (TestServer), không cần DB.</summary>
public class ApiKeyMiddlewareTests
{
    private const string ReadKey = "read-key-123";
    private const string AdminKey = "admin-key-456";

    private static async Task<HttpClient> StartAsync(bool enabled)
    {
        var b = WebApplication.CreateBuilder();
        b.WebHost.UseTestServer();
        b.Services.Configure<AuthOptions>(o =>
        {
            o.Enabled = enabled;
            o.Keys = [new() { Name = "he-thong-x", Key = ReadKey, Role = "read" }, new() { Name = "admin", Key = AdminKey, Role = "admin" }];
        });
        b.Services.AddSingleton<ApiKeyStore>();
        var app = b.Build();
        app.UseMiddleware<ApiKeyMiddleware>();
        // Endpoint giả: trả tên khóa đã nhận diện (hoặc "-")
        app.MapGet("/api/data", (HttpContext c) => c.Caller()?.Name ?? "-");
        app.MapPost("/api/collect", (HttpContext c) => c.Caller()?.Name ?? "-");
        app.MapGet("/hangfire", () => "dashboard");
        app.MapGet("/health", () => "ok");
        app.MapGet("/videos/1", () => "web");
        app.MapAuthEndpoints();
        await app.StartAsync();
        return app.GetTestClient();
    }

    private static HttpRequestMessage Req(HttpMethod m, string url, string? key = null, string? cookie = null)
    {
        var r = new HttpRequestMessage(m, url);
        if (key is not null) r.Headers.Add(ApiKeyMiddleware.Header, key);
        if (cookie is not null) r.Headers.Add("Cookie", $"{ApiKeyMiddleware.Cookie}={cookie}");
        return r;
    }

    [Fact]
    public async Task Disabled_lets_everything_through_like_local_dev()
    {
        var http = await StartAsync(enabled: false);
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Req(HttpMethod.Get, "/api/data"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Req(HttpMethod.Post, "/api/collect"))).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("sai-khoa")]
    public async Task Missing_or_wrong_key_is_401(string? key)
    {
        var http = await StartAsync(enabled: true);
        var res = await http.SendAsync(Req(HttpMethod.Get, "/api/data", key));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("X-Api-Key", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Read_key_can_GET_but_not_POST_or_open_hangfire()
    {
        var http = await StartAsync(enabled: true);
        var get = await http.SendAsync(Req(HttpMethod.Get, "/api/data", ReadKey));
        Assert.Equal("he-thong-x", await get.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(Req(HttpMethod.Post, "/api/collect", ReadKey))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(Req(HttpMethod.Get, "/hangfire", ReadKey))).StatusCode);
    }

    [Fact]
    public async Task Admin_key_can_POST_and_open_hangfire_and_cookie_works_like_header()
    {
        var http = await StartAsync(enabled: true);
        Assert.Equal("admin", await (await http.SendAsync(Req(HttpMethod.Post, "/api/collect", AdminKey))).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Req(HttpMethod.Get, "/hangfire", cookie: AdminKey))).StatusCode);
    }

    [Fact]
    public async Task Health_web_pages_and_login_need_no_key()
    {
        var http = await StartAsync(enabled: true);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/videos/1")).StatusCode);
        var me = await http.GetFromJsonAsync<AuthEndpoints.AuthState>("/api/auth/me");
        Assert.True(me!.Enabled);
        Assert.False(me.LoggedIn);
    }

    [Fact]
    public async Task Login_sets_httponly_cookie_only_for_valid_key()
    {
        var http = await StartAsync(enabled: true);
        var bad = await http.PostAsJsonAsync("/api/auth/login", new AuthEndpoints.LoginRequest("sai"));
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        Assert.False(bad.Headers.Contains("Set-Cookie"));

        var ok = await http.PostAsJsonAsync("/api/auth/login", new AuthEndpoints.LoginRequest(ReadKey));
        var cookie = Assert.Single(ok.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("read", (await ok.Content.ReadFromJsonAsync<AuthEndpoints.AuthState>())!.Role);
    }
}
