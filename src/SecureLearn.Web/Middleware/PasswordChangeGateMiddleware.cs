using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.Authorization;

namespace SecureLearn.Web.Middleware;

/// <summary>
/// The "must change password" gate (design D62). Sits between authentication and authorization. While the signed-in
/// user's password is temporary, EVERY endpoint answers <c>403 password.change_required</c> except those marked
/// <see cref="AllowWhenPasswordChangeRequiredAttribute"/> and anonymous ones (login, csrf, /healthz).
/// <para>
/// The decision uses the <c>lms:must_change_password</c> claim inside the encrypted session ticket. It is put there when
/// the principal is built (login, password-change re-issue) and rebuilt from the database by the security-stamp check
/// at most every minute, so it follows the database closely. A stale cookie cannot bypass the gate: every action that
/// SETS the flag (admin reset) also revokes all the user's sessions and renews the stamp, and the only action that
/// CLEARS it (changing the password) re-issues the current session's ticket and revokes the others. The claim is inside
/// the encrypted ticket, so a client cannot remove it. Placing the gate before authorization also means it wins over
/// role/scope policies, so a temporary-password user learns nothing about other routes.
/// </para>
/// </summary>
internal sealed class PasswordChangeGateMiddleware(RequestDelegate next, ILogger<PasswordChangeGateMiddleware> logger)
{
    public const string Code = "password.change_required";

    public async Task InvokeAsync(HttpContext context, ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(currentUser);

        if (!currentUser.IsAuthenticated || !currentUser.MustChangePassword || IsExempt(context))
        {
            await next(context);
            return;
        }

        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(no route)";
        logger.LogWarning(
            "access.denied 403 user {UserId} {Method} {RouteTemplate} reason password_change_required",
            currentUser.UserId, context.Request.Method, route);
        await RecordAsync(context, currentUser.UserId, route);

        await Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Access denied.",
                type: "https://httpstatuses.io/403",
                detail: "You must change your temporary password before you can use this.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = Code,
                    ["correlationId"] = CorrelationIdMiddleware.GetOrTraceId(context),
                })
            .ExecuteAsync(context);
    }

    private static bool IsExempt(HttpContext context)
    {
        var metadata = context.GetEndpoint()?.Metadata;
        return metadata is not null
            && (metadata.GetMetadata<IAllowAnonymous>() is not null
                || metadata.GetMetadata<AllowWhenPasswordChangeRequiredAttribute>() is not null);
    }

    // Best effort, like the other access.denied rows: route template only (no query, no body), own save and timeout.
    private async Task RecordAsync(HttpContext context, Guid? userId, string route)
    {
        try
        {
            // Resolved only now: requests that pass the gate (and DB-less test hosts) never need the database services.
            var audit = context.RequestServices.GetRequiredService<IAuditLogger>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await audit.WriteNowAsync(
                new AuditEntry(
                    AuditActions.AccessDenied, userId, "endpoint", null,
                    new Dictionary<string, object?>
                    {
                        ["status"] = StatusCodes.Status403Forbidden,
                        ["method"] = context.Request.Method,
                        ["route"] = route,
                        ["policy"] = "(password change required)",
                        ["reason"] = Code,
                    }),
                timeout.Token);
        }
#pragma warning disable CA1031 // Best effort: a failing audit write must not turn the refusal into a 500 (it is logged).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Could not write the access.denied audit row.");
        }
    }
}
