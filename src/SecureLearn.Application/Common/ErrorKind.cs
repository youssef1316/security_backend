namespace SecureLearn.Application.Common;

/// <summary>The category of an expected failure. The web layer maps each kind to one HTTP status.</summary>
public enum ErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
    Unauthorized,

    /// <summary>The request body is bigger than the configured limit (HTTP 413).</summary>
    PayloadTooLarge,

    /// <summary>The request must carry a precondition header (<c>If-Match</c>) and did not (HTTP 428).</summary>
    PreconditionRequired,

    /// <summary>
    /// The request is well-formed but breaks a business rule that depends on stored data (HTTP 422), for example an
    /// assignment weight that would push the course total above 100%. The body is a validation problem like 400.
    /// </summary>
    Unprocessable,
}
