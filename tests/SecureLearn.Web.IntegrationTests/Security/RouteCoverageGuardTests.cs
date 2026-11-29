using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>
/// Keeps <see cref="PrivilegeMatrix"/> honest. It reads the endpoints the running app really serves (no database needed) and
/// fails when a controller action exists that is not in the table (a new route cannot skip the matrix), when the table lists a
/// route that does not exist, when an anonymous route is not marked anonymous in the table (or the other way round), and when an
/// offering route lacks its <c>[RequireCourseAction]</c>.
/// </summary>
public sealed partial class RouteCoverageGuardTests(DevelopmentAppFactory factory) : IClassFixture<DevelopmentAppFactory>
{
    // Routes that are NOT controller actions: the health check, the unknown-/api catch-all and the Development-only
    // OpenAPI document (D99; this fixture runs in Development, and OpenApiTests proves it is absent elsewhere).
    private static readonly string[] NonControllerRoutes = ["/healthz", "/api/{**rest}", "/openapi/v1.json"];

    private sealed record Served(string Method, string Key, string Raw, RouteEndpoint Endpoint);

    [Fact]
    public void Every_controller_action_is_in_the_privilege_matrix_and_every_matrix_row_is_a_real_route()
    {
        var served = ControllerActions().Select(e => $"{e.Method} {e.Key}").Order(StringComparer.Ordinal).ToList();
        var listed = PrivilegeMatrix.Rows.Where(r => r.Controller).Select(r => $"{r.Method} {Normalize(r.Template)}").Order(StringComparer.Ordinal).ToList();

        var missing = served.Except(listed, StringComparer.Ordinal).ToList();
        var stale = listed.Except(served, StringComparer.Ordinal).ToList();

        missing.ShouldBeEmpty($"Controller actions NOT in PrivilegeMatrix.Rows (add a row with the expected answer for every role):{Environment.NewLine}{string.Join(Environment.NewLine, missing)}");
        stale.ShouldBeEmpty($"PrivilegeMatrix rows that match no controller action:{Environment.NewLine}{string.Join(Environment.NewLine, stale)}");
        listed.Count.ShouldBe(listed.Distinct(StringComparer.Ordinal).Count(), "a route is listed twice");
    }

    [Fact]
    public void The_only_endpoints_that_are_not_controller_actions_are_the_health_check_and_the_api_catch_all()
    {
        var others = AllRouteEndpoints()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is null)
            .Select(e => "/" + e.RoutePattern.RawText?.TrimStart('/'))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        others.ShouldBe([.. NonControllerRoutes.Order(StringComparer.Ordinal)],
            "A new non-controller endpoint needs a conscious decision: add it to the matrix and to NonControllerRoutes.");
        PrivilegeMatrix.Rows.Count(r => !r.Controller).ShouldBe(1); // /healthz; the catch-all is covered by D30's own test
    }

    [Fact]
    public void A_route_is_anonymous_in_the_table_exactly_when_the_app_marks_it_AllowAnonymous()
    {
        var mismatches = new List<string>();
        foreach (var action in ControllerActions())
        {
            var row = PrivilegeMatrix.Rows.Single(r => r.Controller && r.Method == action.Method && Normalize(r.Template) == action.Key);
            var appAllowsAnonymous = action.Endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var tableAllowsAnonymous = row.InScope[0] == 'A';
            if (appAllowsAnonymous != tableAllowsAnonymous)
            {
                mismatches.Add($"{row}: AllowAnonymous in the app = {appAllowsAnonymous}, anonymous answer in the table = {row.InScope[0]}");
            }
        }

        mismatches.ShouldBeEmpty(string.Join(Environment.NewLine, mismatches));

        // The three documented exceptions (BACKEND_RULES section 6) and nothing else.
        var anonymous = ControllerActions()
            .Where(a => a.Endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(a => $"{a.Method} {a.Key}")
            .Order(StringComparer.Ordinal);
        anonymous.ShouldBe(["GET api/auth/csrf", "POST api/auth/login"]);
    }

    [Fact]
    public void Every_offering_route_has_a_RequireCourseAction_except_the_students_admin_routes()
    {
        var unguarded = ControllerActions()
            .Where(a => a.Raw.Contains("{offeringId", StringComparison.Ordinal)
                && !a.Raw.StartsWith("api/students-admin/", StringComparison.Ordinal)
                && a.Endpoint.Metadata.GetMetadata<RequireCourseActionAttribute>() is null)
            .Select(a => $"{a.Method} {a.Raw}")
            .ToList();

        unguarded.ShouldBeEmpty($"Offering routes without [RequireCourseAction]:{Environment.NewLine}{string.Join(Environment.NewLine, unguarded)}");
    }

    [Fact]
    public void The_table_is_well_formed()
    {
        foreach (var row in PrivilegeMatrix.Rows)
        {
            row.InScope.Length.ShouldBe(PrivilegeMatrix.Roles.Length, row.ToString());
            row.InScope.ShouldAllBe(c => "UFA".Contains(c, StringComparison.Ordinal), row.ToString()); // N (not linked) only exists out of scope
            if (row.OutOfScope is not null)
            {
                row.OutOfScope.Length.ShouldBe(PrivilegeMatrix.Roles.Length, row.ToString());
                row.OutOfScope.ShouldAllBe(c => "UFNA".Contains(c, StringComparison.Ordinal), row.ToString());
                row.Template.ShouldContain("{o}", customMessage: row.ToString());
                row.OutOfScope[0].ShouldBe(row.InScope[0], row.ToString()); // anonymous is the same everywhere
            }

            if (row.Method is "POST" or "PUT" or "PATCH")
            {
                row.Body.ShouldNotBe(MatrixBody.None, row.ToString());
            }
        }
    }

    private List<Served> ControllerActions() =>
        [.. AllRouteEndpoints()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is { } descriptor
                && descriptor.ControllerTypeInfo.Assembly == typeof(Program).Assembly) // not the test-only controllers
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(method => new Served(method, Normalize(e.RoutePattern.RawText), e.RoutePattern.RawText!.TrimStart('/'), e)))];

    private IEnumerable<RouteEndpoint> AllRouteEndpoints() =>
        factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .Distinct()
            .OfType<RouteEndpoint>();

    // "api/offerings/{offeringId:guid}/materials/{materialId:guid}" and "/api/offerings/{o}/materials/{x}" both become
    // "api/offerings/{}/materials/{}".
    private static string Normalize(string? template) => ParameterPattern().Replace(template ?? string.Empty, "{}").TrimStart('/');

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex ParameterPattern();
}
