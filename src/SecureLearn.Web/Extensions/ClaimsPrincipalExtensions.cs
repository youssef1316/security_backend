using System.Security.Claims;

namespace SecureLearn.Web.Extensions;

internal static class ClaimsPrincipalExtensions
{
    /// <summary>The signed-in user's id from the session claims, or null for an anonymous or malformed principal.</summary>
    public static Guid? GetUserId(this ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true && Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : null;
    }
}
