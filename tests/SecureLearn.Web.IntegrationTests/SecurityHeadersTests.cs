using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests;

public sealed class SecurityHeadersTests(DevelopmentAppFactory factory) : IClassFixture<DevelopmentAppFactory>
{
    private static readonly string[] ExpectedHeaders =
    [
        "X-Content-Type-Options", "X-Frame-Options", "Referrer-Policy", "Permissions-Policy",
        "Cross-Origin-Opener-Policy", "Cross-Origin-Resource-Policy", "Content-Security-Policy",
    ];

    [Theory]
    [InlineData("/healthz")]
    [InlineData("/api/does-not-exist")]
    [InlineData("/api/_test/boom")]
    public async Task Security_headers_are_present(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path);

        foreach (var name in ExpectedHeaders)
        {
            response.Headers.Contains(name).ShouldBeTrue($"{name} missing on {path}");
        }

        Header(response, "X-Content-Type-Options").ShouldBe("nosniff");
        Header(response, "X-Frame-Options").ShouldBe("DENY");
        Header(response, "Referrer-Policy").ShouldBe("strict-origin-when-cross-origin");
        Header(response, "Permissions-Policy").ShouldContain("camera=()");
        Header(response, "Content-Security-Policy").ShouldContain("default-src 'self'");
        Header(response, "Content-Security-Policy").ShouldContain("frame-ancestors 'none'");
        Header(response, "Content-Security-Policy").ShouldContain("object-src 'none'");
    }

    [Fact]
    public async Task Api_responses_are_not_cacheable()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/does-not-exist");

        response.Headers.CacheControl.ShouldNotBeNull();
        response.Headers.CacheControl.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Non_api_responses_do_not_get_no_store()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/healthz");

        (response.Headers.CacheControl?.NoStore ?? false).ShouldBeFalse();
    }

    [Theory]
    [InlineData("/healthz")]
    [InlineData("/api/does-not-exist")]
    [InlineData("/api/_test/boom")]
    public async Task Server_header_is_not_sent(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path);

        response.Headers.Contains("Server").ShouldBeFalse();
    }

    [Fact]
    public async Task Hsts_is_sent_over_https_outside_Development()
    {
        using var production = new AppFactory("Production");
        using var client = production.CreateClient(new() { BaseAddress = new Uri("https://lms.example.edu") });

        using var response = await client.GetAsync("/healthz");

        Header(response, "Strict-Transport-Security").ShouldContain("max-age=31536000");
        Header(response, "Strict-Transport-Security").ShouldContain("includeSubDomains");
    }

    [Fact]
    public async Task Hsts_is_not_sent_in_Development()
    {
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://lms.example.edu") });

        using var response = await client.GetAsync("/healthz");

        response.Headers.Contains("Strict-Transport-Security").ShouldBeFalse();
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : string.Empty;
}
