using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Routing;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.Extensions;
using SecureLearn.Web.Middleware;
using ApiErrors = SecureLearn.Application.Common.Errors; // 'Errors' alone would resolve to the namespace SecureLearn.Web.Errors

namespace SecureLearn.Web.Authorization;

/// <summary>
/// Runs after every authorization decision (guide section 10.3 / 13.3). It does three things when access is refused:
///
/// 1. Signed-in caller refused (403, or 404 when <see cref="CourseAccessFailure"/> says "not linked"): logs a Serilog
///    warning AND writes an <c>access.denied</c> audit row (own save, so it survives whatever the request does next).
///    Both carry user id, HTTP method, ROUTE TEMPLATE (never the real path, query string or body), the policy and the
///    failed requirement, and the correlation id.
/// 2. Anonymous caller (401): Serilog debug line only, NO audit row and no database call. Bots probe unknown routes all
///    day (every unknown /api route answers 401 to anonymous callers, D30); one audit row each would flood the
///    append-only table, and there is no user to attribute it to. The request log already records every 401.
/// 3. "Not linked" becomes a plain 404 ProblemDetails identical to a missing resource, so the caller learns nothing about
///    whether the offering exists (unless a stacked role policy also failed: then it is 403, D57). Everything else is handed to the framework's default handler, so 401 and 403 are
///    exactly what they were before.
///
/// The audit write is best effort: if it fails the failure is logged and the caller is still refused.
/// </summary>
internal sealed class AccessDeniedResultHandler(ILogger<AccessDeniedResultHandler> logger) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(
        RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Challenged)
        {
            logger.LogDebug("access.denied 401 anonymous {Method} {RouteTemplate}", context.Request.Method, RouteTemplate(context));
        }
        else if (authorizeResult.Forbidden)
        {
            var failure = authorizeResult.AuthorizationFailure;
            var course = failure?.FailureReasons.OfType<CourseAccessFailure>().FirstOrDefault();
            // A failed ROLE gate (for example a Student on a Course Director route) is 403 whatever the offering is: the
            // answer does not depend on the offering id, so it reveals nothing, and it tells the caller the route is not theirs.
            var roleGateFailed = course is not null && await RoleGateFailedAsync(context);
            var notLinked = course?.Decision == CourseAccessDecision.NotLinked && !roleGateFailed;
            var status = notLinked ? StatusCodes.Status404NotFound : StatusCodes.Status403Forbidden;

            await RecordDenialAsync(context, failure, course, status);

            if (notLinked)
            {
                await WriteNotFoundAsync(context);
                return;
            }
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }

    // Stacked policies are evaluated together and the course-scope handler's explicit failure hides the role requirement's
    // own result, so the role gates of the endpoint are checked again here against the signed-in user's role claims.
    private static async Task<bool> RoleGateFailedAsync(HttpContext context)
    {
        var provider = context.RequestServices.GetRequiredService<IAuthorizationPolicyProvider>();
        var names = context.GetEndpoint()?.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(data => data.Policy)
            .Where(name => !string.IsNullOrEmpty(name))
            .Distinct(StringComparer.Ordinal) ?? [];

        foreach (var name in names)
        {
            var policy = await provider.GetPolicyAsync(name!);
            foreach (var roles in policy?.Requirements.OfType<RolesAuthorizationRequirement>() ?? [])
            {
                if (!roles.AllowedRoles.Any(context.User.IsInRole))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private async Task RecordDenialAsync(HttpContext context, AuthorizationFailure? failure, CourseAccessFailure? course, int status)
    {
        var userId = context.User.GetUserId();
        var method = context.Request.Method;
        var route = RouteTemplate(context);
        var policies = PolicyNames(context);
        var requirement = RequirementNames(failure, course);
        var reason = course?.Message ?? "policy";

        logger.LogWarning(
            "access.denied {Status} user {UserId} {Method} {RouteTemplate} policy {Policy} requirement {Requirement} reason {Reason} offering {OfferingId}",
            status, userId, method, route, policies, requirement, reason, course?.OfferingId);

        var values = new Dictionary<string, object?>
        {
            ["status"] = status,
            ["method"] = method,
            ["route"] = route,
            ["policy"] = policies,
            ["requirement"] = requirement,
            ["reason"] = reason,
        };
        var entry = new AuditEntry(
            AuditActions.AccessDenied,
            userId,
            course?.OfferingId is null ? "endpoint" : "offering",
            course?.OfferingId?.ToString(),
            values);

        try
        {
            // Its own short timeout, not the request token: a caller that disconnects must not erase the record.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await context.RequestServices.GetRequiredService<IAuditLogger>().WriteNowAsync(entry, timeout.Token);
        }
#pragma warning disable CA1031 // Best effort: a failing audit write must not turn the refusal into a 500 (it is logged).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Could not write the access.denied audit row.");
        }
    }

    // Same body shape as every other 404 (ErrorKind.NotFound mapping), with the correlation id.
    private static Task WriteNotFoundAsync(HttpContext context)
    {
        var notFound = ApiErrors.NotFound();
        return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found.",
                type: "https://httpstatuses.io/404",
                detail: notFound.Message,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = notFound.Code,
                    ["correlationId"] = CorrelationIdMiddleware.GetOrTraceId(context),
                })
            .ExecuteAsync(context);
    }

    private static string RouteTemplate(HttpContext context) =>
        (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(no route)";

    private static string PolicyNames(HttpContext context)
    {
        var names = context.GetEndpoint()?.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(data => data.Policy)
            .Where(name => !string.IsNullOrEmpty(name))
            .ToArray();
        return names is { Length: > 0 } ? string.Join(", ", names) : "(fallback)";
    }

    private static string RequirementNames(AuthorizationFailure? failure, CourseAccessFailure? course)
    {
        var names = new List<string>();
        if (course is not null)
        {
            names.Add($"CourseScope({course.Action})");
        }

        if (failure is not null)
        {
            names.AddRange(failure.FailedRequirements.Select(requirement => requirement switch
            {
                RolesAuthorizationRequirement roles => $"Roles({string.Join('|', roles.AllowedRoles)})",
                _ => requirement.GetType().Name,
            }));
        }

        return names.Count > 0 ? string.Join(", ", names) : "unknown";
    }
}
