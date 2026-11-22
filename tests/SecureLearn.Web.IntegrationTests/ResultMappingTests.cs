using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests;

// Result -> HTTP status mapping (ResultExtensions), exercised through the real pipeline.
public sealed class ResultMappingTests(DevelopmentAppFactory factory) : IClassFixture<DevelopmentAppFactory>
{
    [Theory]
    [InlineData("validation", HttpStatusCode.BadRequest, "test.invalid")]
    [InlineData("unauthorized", HttpStatusCode.Unauthorized, "auth.unauthorized")]
    [InlineData("forbidden", HttpStatusCode.Forbidden, "access.forbidden")]
    [InlineData("notfound", HttpStatusCode.NotFound, "test.not_found")]
    [InlineData("conflict", HttpStatusCode.Conflict, "resource.conflict")]
    public async Task Failed_results_become_problem_details(string kind, HttpStatusCode expected, string code)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/_test/result/{kind}");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();

        response.StatusCode.ShouldBe(expected);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        json.GetProperty("status").GetInt32().ShouldBe((int)expected);
        json.GetProperty("code").GetString().ShouldBe(code);
        json.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Validation_result_lists_the_fields()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/_test/result/validation");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();

        json.GetProperty("errors").GetProperty("name")[0].GetString().ShouldBe("Name is required.");
    }

    [Fact]
    public async Task Successful_results_map_to_200_201_and_204()
    {
        using var client = factory.CreateClient();

        using var ok = await client.GetAsync("/api/_test/result/ok");
        using var created = await client.GetAsync("/api/_test/result/created");
        using var noContent = await client.GetAsync("/api/_test/result/nocontent");

        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ok.Content.ReadAsStringAsync()).ShouldBe("hello");
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        noContent.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }
}
