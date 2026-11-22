using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using SecureLearn.Infrastructure.Identity;

namespace SecureLearn.Web.IntegrationTests.Identity;

public sealed class CurrentUserTests
{
    [Fact]
    public void Without_an_http_request_the_user_is_anonymous()
    {
        var user = new CurrentUser(new HttpContextAccessor());

        user.IsAuthenticated.ShouldBeFalse();
        user.UserId.ShouldBeNull();
        user.Email.ShouldBeNull();
        user.Roles.ShouldBeEmpty();
    }

    [Fact]
    public void An_unauthenticated_principal_is_anonymous_even_if_it_carries_claims()
    {
        // No authenticationType => IsAuthenticated is false.
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())]);
        var user = ForPrincipal(new ClaimsPrincipal(identity));

        user.IsAuthenticated.ShouldBeFalse();
        user.UserId.ShouldBeNull();
    }

    [Fact]
    public void An_authenticated_principal_exposes_id_email_and_roles()
    {
        var id = Guid.NewGuid();
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, id.ToString()),
                new Claim(ClaimTypes.Email, "a@example.edu"),
                new Claim(ClaimTypes.Role, "TA"),
                new Claim(ClaimTypes.Role, "TA"),
                new Claim(ClaimTypes.Role, "Lecturer"),
            ],
            authenticationType: "test");
        var user = ForPrincipal(new ClaimsPrincipal(identity));

        user.IsAuthenticated.ShouldBeTrue();
        user.UserId.ShouldBe(id);
        user.Email.ShouldBe("a@example.edu");
        user.Roles.OrderBy(r => r, StringComparer.Ordinal).ShouldBe(["Lecturer", "TA"]);
    }

    [Fact]
    public void A_malformed_id_claim_gives_a_null_id_instead_of_throwing()
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "not-a-guid")], "test");
        var user = ForPrincipal(new ClaimsPrincipal(identity));

        user.IsAuthenticated.ShouldBeTrue();
        user.UserId.ShouldBeNull();
    }

    private static CurrentUser ForPrincipal(ClaimsPrincipal principal) =>
        new(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } });
}
