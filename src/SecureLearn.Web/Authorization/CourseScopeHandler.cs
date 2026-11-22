using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using SecureLearn.Application.Abstractions;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Authorization;

/// <summary>
/// Runs <see cref="ICourseAccessService"/> for a <see cref="CourseScopeRequirement"/>. The offering id comes from the
/// route value <c>offeringId</c> (never from the body or the query string). Fails closed: no user, no usable offering id
/// or ANY exception means "denied".
/// <para>The access service is looked up only when a check really runs (not injected): ASP.NET builds every registered
/// authorization handler whenever it builds the authorization service, so injecting the service would open a database
/// context for requests that never needed one (for example <c>/healthz</c>).</para>
/// A refusal records its reason so the result handler can answer 404 or 403.
/// </summary>
internal sealed class CourseScopeHandler(ILogger<CourseScopeHandler> logger)
    : AuthorizationHandler<CourseScopeRequirement>
{
    public const string RouteKey = "offeringId";

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, CourseScopeRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        var userId = context.User.GetUserId();
        var http = context.Resource as HttpContext;
        var routeValue = http?.GetRouteValue(RouteKey)?.ToString();
        Guid? offeringId = Guid.TryParse(routeValue, out var parsed) && parsed != Guid.Empty ? parsed : null;

        if (userId is null || http is null || offeringId is null)
        {
            // A course action on a route without {offeringId} is a programming mistake: log it and deny.
            logger.LogError("Course scope check could not run (user known: {HasUser}, offering id in route: {HasOffering}).",
                userId is not null, offeringId is not null);
            context.Fail(new CourseAccessFailure(this, requirement.Action, offeringId, CourseAccessDecision.Forbidden, "course.check_not_possible"));
            return;
        }

        CourseAccessDecision decision;
        try
        {
            decision = await http.RequestServices.GetRequiredService<ICourseAccessService>()
                .CheckAsync(userId.Value, offeringId.Value, requirement.Action, http.RequestAborted);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            throw; // the caller went away: nothing to decide
        }
#pragma warning disable CA1031 // Fail closed: ANY other failure inside an authorization check means "deny" (BACKEND_RULES section 8).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Course scope check failed; access denied.");
            context.Fail(new CourseAccessFailure(this, requirement.Action, offeringId, CourseAccessDecision.Forbidden, "course.check_failed"));
            return;
        }

        if (decision == CourseAccessDecision.Allowed)
        {
            context.Succeed(requirement);
            return;
        }

        context.Fail(new CourseAccessFailure(
            this, requirement.Action, offeringId, decision,
            decision == CourseAccessDecision.NotLinked ? "course.not_linked" : "course.forbidden"));
    }
}
