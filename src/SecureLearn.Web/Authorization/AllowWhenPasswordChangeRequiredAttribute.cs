namespace SecureLearn.Web.Authorization;

/// <summary>
/// Marks the few endpoints a user with a temporary password may still call (design D62): <c>GET /api/me</c>,
/// <c>POST /api/me/password</c> and <c>POST /api/auth/logout</c> (<c>GET /api/auth/csrf</c> is anonymous, so the gate
/// never applies to it). Everything else is refused with 403 <c>password.change_required</c> by
/// <see cref="Middleware.PasswordChangeGateMiddleware"/>. New endpoints are blocked by default: a forgotten attribute can
/// only make a route stricter, never open a hole.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class AllowWhenPasswordChangeRequiredAttribute : Attribute;
