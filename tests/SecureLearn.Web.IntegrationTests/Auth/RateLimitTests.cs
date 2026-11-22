using System.Net;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests.Auth;

/// <summary>
/// 429 behaviour. These start the app with tiny limits and need no database: the limiter runs before authentication,
/// so even requests that would be rejected later (400/401) are counted.
/// </summary>
public sealed class RateLimitTests
{
    private static AppFactory With(params (string Key, string Value)[] settings) =>
        new("Development", settings.ToDictionary(s => s.Key, s => (string?)s.Value, StringComparer.Ordinal));

    [Fact]
    public async Task Login_is_limited_per_client_and_answers_429_with_retry_after()
    {
        using var factory = With(("RateLimiting:Login:PermitLimit", "2"));
        using var client = new ApiClient(factory);
        var body = new { email = "a@example.edu", password = "x" };

        var first = await client.PostAsync("/api/auth/login", body, withCsrf: false);
        var second = await client.PostAsync("/api/auth/login", body, withCsrf: false);
        var third = await client.PostAsync("/api/auth/login", body, withCsrf: false);

        first.StatusCode.ShouldBe(HttpStatusCode.BadRequest); // counted, then rejected by CSRF
        second.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        third.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        third.Headers.Contains("Retry-After").ShouldBeTrue();
        (await ApiClient.ReadAsync(third)).GetProperty("status").GetInt32().ShouldBe(429);
    }

    [Fact]
    public async Task Password_change_has_its_own_limit()
    {
        using var factory = With(("RateLimiting:Password:PermitLimit", "2"));
        using var client = new ApiClient(factory);
        var body = new { currentPassword = "x", newPassword = "y" };

        var first = await client.PostAsync("/api/me/password", body, withCsrf: false);
        await client.PostAsync("/api/me/password", body, withCsrf: false);
        var third = await client.PostAsync("/api/me/password", body, withCsrf: false);
        var loginStillWorks = await client.PostAsync("/api/auth/login", new { email = "a@example.edu", password = "x" }, withCsrf: false);

        first.StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // not signed in; still counted
        third.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        loginStillWorks.StatusCode.ShouldBe(HttpStatusCode.BadRequest); // a different policy: not limited
    }

    [Fact]
    public async Task Upload_policy_limits_upload_routes()
    {
        using var factory = With(("RateLimiting:Upload:PermitLimit", "1"));
        using var client = new ApiClient(factory);

        var first = await client.PostAsync("/api/_test/upload-limited");
        var second = await client.PostAsync("/api/_test/upload-limited");

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task The_global_limit_applies_to_every_route()
    {
        using var factory = With(("RateLimiting:Global:PermitLimit", "3"));
        using var client = new ApiClient(factory);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            using var response = await client.GetAsync("/healthz");
            statuses.Add(response.StatusCode);
        }

        statuses.ShouldBe([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests]);
    }

    [Fact]
    public async Task Default_limits_follow_the_guide()
    {
        using var factory = new AppFactory("Development");
        using var client = new ApiClient(factory);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++)
        {
            using var response = await client.PostAsync("/api/auth/login", new { email = "a@example.edu", password = "x" }, withCsrf: false);
            statuses.Add(response.StatusCode);
        }

        statuses.Count(s => s == HttpStatusCode.TooManyRequests).ShouldBe(1); // 5 per minute, the 6th is refused
    }
}
