using System.Net;
using System.Text.RegularExpressions;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests;

// Design decision D99: the OpenAPI document and Swagger UI exist in Development only.
public sealed partial class OpenApiTests
{
    [Fact]
    public async Task Development_serves_the_OpenAPI_document_anonymously_with_the_csrf_header_scheme()
    {
        using var factory = new AppFactory("Development");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.ShouldContain("\"/api/auth/login\"");
        body.ShouldContain("X-XSRF-TOKEN");
    }

    [Fact]
    public async Task Development_serves_Swagger_UI_without_inline_scripts_so_the_CSP_still_holds()
    {
        using var factory = new AppFactory("Development");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/swagger/index.html", UriKind.Relative));
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("script-src 'self'");
        // Every <script> must load from a file: the CSP has no 'unsafe-inline' for scripts.
        InlineScript().IsMatch(html).ShouldBeFalse();
    }

    [Theory]
    [InlineData("Production", "/openapi/v1.json")]
    [InlineData("Production", "/swagger/index.html")]
    [InlineData("Staging", "/openapi/v1.json")]
    [InlineData("Staging", "/swagger/index.html")]
    public async Task Outside_Development_the_API_docs_do_not_exist(string environment, string path)
    {
        using var factory = new AppFactory(environment);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldNotBe(HttpStatusCode.OK);
        body.ShouldNotContain("openapi", Case.Insensitive);
        body.ShouldNotContain("swagger", Case.Insensitive);
    }

    [GeneratedRegex(@"<script(?![^>]*\bsrc=)[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InlineScript();
}
