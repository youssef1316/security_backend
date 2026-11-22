using System.Net;
using System.Text.Json;
using SecureLearn.Web.IntegrationTests.Infrastructure;
using SecureLearn.Web.Middleware;

namespace SecureLearn.Web.IntegrationTests;

public sealed class CorrelationIdTests(DevelopmentAppFactory factory) : IClassFixture<DevelopmentAppFactory>
{
    [Fact]
    public async Task A_missing_id_is_generated_and_echoed()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/healthz");

        response.Headers.TryGetValues("X-Correlation-ID", out var values).ShouldBeTrue();
        values!.Single().Length.ShouldBeInRange(8, 64);
    }

    [Fact]
    public async Task A_well_formed_incoming_id_is_kept_and_appears_in_the_error_body()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/_test/result/notfound" /* anonymous test endpoint: a real unknown route now answers 401 */);
        request.Headers.Add("X-Correlation-ID", "client-id-1234");

        using var response = await client.SendAsync(request);
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Headers.GetValues("X-Correlation-ID").Single().ShouldBe("client-id-1234");
        json.GetProperty("correlationId").GetString().ShouldBe("client-id-1234");
    }

    [Theory]
    [InlineData("short")] // too short
    [InlineData("has space in it 123")] // unsafe character
    [InlineData("semi;colon;1234567")] // unsafe character
    public async Task A_malformed_incoming_id_is_replaced(string incoming)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/healthz");
        request.Headers.TryAddWithoutValidation("X-Correlation-ID", incoming);

        using var response = await client.SendAsync(request);

        response.Headers.GetValues("X-Correlation-ID").Single().ShouldNotBe(incoming);
    }

    [Fact]
    public async Task An_overlong_incoming_id_is_replaced()
    {
        using var client = factory.CreateClient();
        var tooLong = new string('a', 65);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/healthz");
        request.Headers.Add("X-Correlation-ID", tooLong);

        using var response = await client.SendAsync(request);

        response.Headers.GetValues("X-Correlation-ID").Single().ShouldNotBe(tooLong);
    }

    [Theory]
    [InlineData("abcdefgh", true)]
    [InlineData("3f2b8c1e-aaaa-bbbb-cccc-0123456789ab", true)]
    [InlineData("a.b_c-d.1234", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("abcdefg", false)]
    [InlineData("abc\r\ndefgh", false)]
    [InlineData("abc<script>1", false)]
    public void IsWellFormed_rules(string? value, bool expected) =>
        CorrelationIdMiddleware.IsWellFormed(value).ShouldBe(expected);
}
