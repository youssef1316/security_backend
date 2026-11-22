using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using SecureLearn.Application.Abstractions;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>
/// Reads the signed-in user from the current request's claims. Safe when there is no HTTP request (background work)
/// or no signed-in user: it reports "not authenticated" and null ids instead of throwing.
/// </summary>
internal sealed class CurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId => ParseGuid(ClaimTypes.NameIdentifier);

    public string? Email => IsAuthenticated ? Principal!.FindFirstValue(ClaimTypes.Email) : null;

    public IReadOnlyCollection<string> Roles =>
        IsAuthenticated
            ? Principal!.FindAll(ClaimTypes.Role).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToArray()
            : [];

    public bool MustChangePassword =>
        IsAuthenticated && string.Equals(Principal!.FindFirstValue(SessionClaims.MustChangePassword), "true", StringComparison.Ordinal);

    public Guid? SessionId => ParseGuid(SessionClaims.SessionId);

    private Guid? ParseGuid(string claimType)
    {
        if (!IsAuthenticated)
        {
            return null;
        }

        var raw = Principal!.FindFirstValue(claimType);
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}
