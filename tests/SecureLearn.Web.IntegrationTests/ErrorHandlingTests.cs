using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests;

public sealed class ErrorHandlingTests(DevelopmentAppFactory factory) : IClassFixture<DevelopmentAppFactory>
{
    [Fact]
    public async Task Unknown_api_route_for_an_anonymous_caller_returns_401_problem_details_with_correlation_id()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/x");
        var body = await response.Content.ReadAsStringAsync();

        // S4 decision: the fallback authorization policy applies to the /api catch-all, so an anonymous caller cannot
        // tell which routes exist (401 for every unknown route). A signed-in caller gets 404: see AuthFlowTests.
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var json = JsonDocument.Parse(body).RootElement;
        json.GetProperty("status").GetInt32().ShouldBe(401);
        json.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace();
        AssertNoLeak(body);
    }

    [Fact]
    public async Task Unknown_api_route_with_any_method_returns_401_when_anonymous()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/does/not/exist", new { a = 1 });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Unhandled_exception_returns_500_problem_details_without_exception_text()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/_test/boom");
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var json = JsonDocument.Parse(body).RootElement;
        json.GetProperty("status").GetInt32().ShouldBe(500);
        json.GetProperty("title").GetString().ShouldBe("An unexpected error occurred.");
        json.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace();
        json.TryGetProperty("exception", out _).ShouldBeFalse();
        body.ShouldNotContain(TestOnlyController.SecretText);
        AssertNoLeak(body);
    }

    [Fact]
    public async Task Unhandled_exception_in_Production_also_leaks_nothing()
    {
        using var production = new AppFactory("Production");
        using var client = production.CreateClient();

        using var response = await client.GetAsync("/api/_test/boom");
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        body.ShouldNotContain(TestOnlyController.SecretText);
        AssertNoLeak(body);
    }

    [Fact]
    public async Task Domain_exception_returns_400_with_a_stable_code_but_not_the_message()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/_test/domain");
        var json = (await response.Content.ReadFromJsonAsync<JsonElement>());

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.GetProperty("code").GetString().ShouldBe("test.rule_broken");
        json.GetProperty("title").GetString().ShouldBe("The request could not be processed.");
    }

    [Fact]
    public async Task Error_responses_still_carry_security_and_correlation_headers()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/_test/boom");

        response.Headers.Contains("X-Content-Type-Options").ShouldBeTrue();
        response.Headers.Contains("Content-Security-Policy").ShouldBeTrue();
        response.Headers.Contains("X-Correlation-ID").ShouldBeTrue();
        response.Headers.CacheControl?.NoStore.ShouldBeTrue();
    }

    private static void AssertNoLeak(string body)
    {
        body.ShouldNotContain("   at ");
        body.ShouldNotContain("StackTrace", Case.Insensitive);
        body.ShouldNotContain(".cs:line");
    }
}
