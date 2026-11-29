using System.Net;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests;

// Design decision D1: CORS exists in Development only, for exact origins.
public sealed class CorsTests
{
    private const string AllowedOrigin = "https://localhost:5173";
    private const string EvilOrigin = "http://evil.example";

    [Fact]
    public async Task Development_allows_the_configured_origin_with_credentials()
    {
        using var factory = new AppFactory("Development");
        using var client = factory.CreateClient();

        using var response = await Get(client, "/healthz", AllowedOrigin);

        response.Headers.GetValues("Access-Control-Allow-Origin").Single().ShouldBe(AllowedOrigin);
        response.Headers.GetValues("Access-Control-Allow-Credentials").Single().ShouldBe("true");
    }

    [Fact]
    public async Task Development_does_not_allow_other_origins()
    {
        using var factory = new AppFactory("Development");
        using var client = factory.CreateClient();

        using var response = await Get(client, "/healthz", EvilOrigin);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
        response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
    }

    [Fact]
    public async Task Development_preflight_allows_only_the_listed_headers_and_origin()
    {
        using var factory = new AppFactory("Development");
        using var client = factory.CreateClient();

        using var allowed = await Preflight(client, AllowedOrigin, "POST", "content-type,x-xsrf-token");
        using var evil = await Preflight(client, EvilOrigin, "POST", "content-type,x-xsrf-token");
        using var badHeader = await Preflight(client, AllowedOrigin, "POST", "authorization");

        allowed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        allowed.Headers.GetValues("Access-Control-Allow-Origin").Single().ShouldBe(AllowedOrigin);
        allowed.Headers.GetValues("Access-Control-Allow-Credentials").Single().ShouldBe("true");
        evil.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
        // For a header that is not on the list the browser refuses the real request because it is missing from
        // Access-Control-Allow-Headers.
        allowed.Headers.GetValues("Access-Control-Allow-Headers").Single().ShouldContain("X-XSRF-TOKEN", Case.Insensitive);
        (badHeader.Headers.TryGetValues("Access-Control-Allow-Headers", out var granted) ? string.Join(",", granted) : string.Empty)
            .ShouldNotContain("authorization", Case.Insensitive);
    }

    [Fact]
    public async Task Development_allows_If_Match_and_exposes_ETag_for_the_grade_edit()
    {
        using var factory = new AppFactory("Development");
        using var client = factory.CreateClient();

        using var preflight = await Preflight(client, AllowedOrigin, "PATCH", "content-type,x-xsrf-token,if-match");
        using var simple = await Get(client, "/healthz", AllowedOrigin);

        preflight.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        preflight.Headers.GetValues("Access-Control-Allow-Headers").Single().ShouldContain("If-Match", Case.Insensitive);
        preflight.Headers.GetValues("Access-Control-Allow-Methods").Single().ShouldContain("PATCH");
        simple.Headers.GetValues("Access-Control-Expose-Headers").Single().ShouldContain("ETag");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Outside_Development_there_are_no_CORS_headers(string environment)
    {
        using var factory = new AppFactory(environment);
        using var client = factory.CreateClient();

        using var simple = await Get(client, "/healthz", AllowedOrigin);
        using var preflight = await Preflight(client, AllowedOrigin, "POST", "content-type");

        simple.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
        simple.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
        preflight.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Startup_throws_outside_Development_when_dev_origins_are_set(string environment)
    {
        using var factory = new AppFactory(environment, new Dictionary<string, string?> { ["Cors:DevOrigins:0"] = AllowedOrigin });

        var exception = Should.Throw<Exception>(() => factory.CreateClient());

        Flatten(exception).ShouldContain("Cors:DevOrigins");
    }

    [Theory]
    [InlineData("*")]
    [InlineData("https://localhost:5173/")]
    [InlineData("https://localhost:5173/path")]
    [InlineData("not a url")]
    public void Startup_throws_in_Development_for_a_malformed_origin(string origin)
    {
        using var factory = new AppFactory("Development", new Dictionary<string, string?> { ["Cors:DevOrigins:0"] = origin });

        var exception = Should.Throw<Exception>(() => factory.CreateClient());

        Flatten(exception).ShouldContain("Cors:DevOrigins");
    }

    private static Task<HttpResponseMessage> Get(HttpClient client, string path, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Origin", origin);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> Preflight(HttpClient client, string origin, string method, string headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/anything");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", headers);
        return client.SendAsync(request);
    }

    // WebApplicationFactory may wrap the startup exception; look through the whole chain.
    private static string Flatten(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            messages.Add(current.Message);
        }

        return string.Join(" | ", messages);
    }
}
