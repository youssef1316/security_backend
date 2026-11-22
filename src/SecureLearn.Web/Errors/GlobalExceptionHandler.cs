using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Web.Errors;

/// <summary>
/// The last line of defence: turns any unhandled exception into a ProblemDetails response. The client only ever
/// gets a generic title and the correlation id (added by <c>CustomizeProblemDetails</c>); the exception text and
/// stack trace go to the server log only.
/// </summary>
internal sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IProblemDetailsService problemDetails)
    : IExceptionHandler
{
    // Non-standard status that proxies use for "client closed the request".
    private const int ClientClosedRequest = 499;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            // The caller went away; nobody is left to read a body.
            httpContext.Response.StatusCode = ClientClosedRequest;
            return true;
        }

        var (status, title) = exception switch
        {
            DomainException => (StatusCodes.Status400BadRequest, "The request could not be processed."),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "The record was changed by someone else."),
            BadHttpRequestException => (StatusCodes.Status400BadRequest, "Bad request."),
            _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred."),
        };

        if (status >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Unhandled exception while processing {Method} {Path}",
                httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning("Handled {ExceptionType} with status {Status}", exception.GetType().Name, status);
        }

        var problem = new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = status,
            Title = title,
            Type = $"https://httpstatuses.io/{status}",
        };

        // A DomainException code is a stable key (never the message), so it is safe and useful to the client.
        if (exception is DomainException domain)
        {
            problem.Extensions["code"] = domain.Code;
        }

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = null, // deliberately not passed: it must never reach the response
        });
    }
}
