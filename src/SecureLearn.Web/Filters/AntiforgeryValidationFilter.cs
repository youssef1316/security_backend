using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SecureLearn.Web.Filters;

/// <summary>
/// Global CSRF check: every request that can change state (anything except GET/HEAD/OPTIONS/TRACE) must carry a valid
/// <c>X-XSRF-TOKEN</c> header matching the <c>__Host-lms_af</c> cookie, otherwise the answer is 400. Same behaviour as
/// MVC's AutoValidateAntiforgeryToken, written as our own filter because that built-in one is only registered when
/// the app adds MVC views, which an API does not. An action can opt out with [IgnoreAntiforgeryToken] (used only by
/// test-only endpoints). GET endpoints must never change state, because they are not protected.
/// </summary>
internal sealed class AntiforgeryValidationFilter(IAntiforgery antiforgery, ILogger<AntiforgeryValidationFilter> logger)
    : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var request = context.HttpContext.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method))
        {
            return;
        }

        if (context.ActionDescriptor.EndpointMetadata.OfType<IgnoreAntiforgeryTokenAttribute>().Any())
        {
            return;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            // Route template only, never the token or the query string.
            logger.LogWarning("csrf_rejected route={Route}", context.ActionDescriptor.AttributeRouteInfo?.Template);
            context.Result = new StatusCodeResult(StatusCodes.Status400BadRequest);
        }
    }
}
