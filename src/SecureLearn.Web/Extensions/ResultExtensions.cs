using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Common;
using SecureLearn.Web.Middleware;

namespace SecureLearn.Web.Extensions;

/// <summary>
/// Turns a service <see cref="Result"/> into an HTTP response. Controllers stay thin: bind, call the service,
/// return <c>result.ToActionResult(this)</c>. Validation 400, Unprocessable 422, Unauthorized 401, Forbidden 403, NotFound 404, Conflict 409.
/// </summary>
internal static class ResultExtensions
{
    public static IActionResult ToActionResult(this Result result, ControllerBase controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return result.IsSuccess ? controller.NoContent() : result.Error!.ToProblem(controller);
    }

    public static IActionResult ToActionResult<T>(this Result<T> result, ControllerBase controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return result.IsSuccess ? controller.Ok(result.Value) : result.Error!.ToProblem(controller);
    }

    /// <summary>Same as <see cref="ToActionResult{T}"/> but lets the caller shape the success response (e.g. 201 Created).</summary>
    public static IActionResult ToActionResult<T>(this Result<T> result, ControllerBase controller, Func<T, IActionResult> onSuccess)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(onSuccess);
        return result.IsSuccess ? onSuccess(result.Value!) : result.Error!.ToProblem(controller);
    }

    public static IActionResult ToProblem(this Error error, ControllerBase controller)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(controller);

        if (error.Kind is ErrorKind.Validation or ErrorKind.Unprocessable)
        {
            // Same body for both: 400 = the request is malformed, 422 = well-formed but breaks a stored-data rule.
            var statusCode = error.Kind == ErrorKind.Validation ? StatusCodes.Status400BadRequest : StatusCodes.Status422UnprocessableEntity;
            var fields = error.Fields is null
                ? new Dictionary<string, string[]>()
                : error.Fields.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            var validation = new ValidationProblemDetails(fields)
            {
                Status = statusCode,
                Title = "One or more validation errors occurred.",
                Type = $"https://httpstatuses.io/{statusCode}",
                Detail = error.Message,
            };
            validation.Extensions["code"] = error.Code;
            // Built by hand (not through ProblemDetailsFactory), so the correlation id is added here.
            validation.Extensions["correlationId"] = CorrelationIdMiddleware.GetOrTraceId(controller.HttpContext);
            return new ObjectResult(validation) { StatusCode = statusCode };
        }

        var status = error.Kind switch
        {
            ErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            ErrorKind.NotFound => StatusCodes.Status404NotFound,
            ErrorKind.Conflict => StatusCodes.Status409Conflict,
            ErrorKind.PayloadTooLarge => StatusCodes.Status413PayloadTooLarge,
            ErrorKind.PreconditionRequired => StatusCodes.Status428PreconditionRequired,
            _ => StatusCodes.Status500InternalServerError,
        };

        // The factory adds traceId and, through CustomizeProblemDetails, the correlationId.
        var problem = controller.ProblemDetailsFactory.CreateProblemDetails(
            controller.HttpContext,
            statusCode: status,
            title: Title(status),
            type: $"https://httpstatuses.io/{status}",
            detail: error.Message);
        problem.Extensions["code"] = error.Code;
        return new ObjectResult(problem) { StatusCode = status };
    }

    private static string Title(int status) => status switch
    {
        StatusCodes.Status401Unauthorized => "Authentication is required.",
        StatusCodes.Status403Forbidden => "Access denied.",
        StatusCodes.Status404NotFound => "Not found.",
        StatusCodes.Status409Conflict => "Conflict.",
        StatusCodes.Status413PayloadTooLarge => "The upload is too large.",
        StatusCodes.Status428PreconditionRequired => "A precondition is required.",
        _ => "An unexpected error occurred.",
    };
}
