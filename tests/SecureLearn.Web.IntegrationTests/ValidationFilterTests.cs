using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests;

public sealed class ValidationFilterTests(DevelopmentAppFactory factory) : IClassFixture<DevelopmentAppFactory>
{
    [Fact]
    public async Task Invalid_body_returns_400_validation_problem_details_without_echoing_the_value()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/_test/validate", new { name = "far-too-long-value" });
        var body = await response.Content.ReadAsStringAsync();
        var json = JsonDocument.Parse(body).RootElement;

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.GetProperty("errors").TryGetProperty("name", out _).ShouldBeTrue();
        json.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace();
        body.ShouldNotContain("far-too-long-value");
    }

    [Fact]
    public async Task Empty_name_is_rejected()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/_test/validate", new { name = "" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Valid_body_reaches_the_action()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/_test/validate", new { name = "ok" });
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        json.GetProperty("received").GetString().ShouldBe("ok");
    }
}
