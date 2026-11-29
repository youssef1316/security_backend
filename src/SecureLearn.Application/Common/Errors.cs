namespace SecureLearn.Application.Common;

/// <summary>Factory methods so services build <see cref="Error"/> values the same way everywhere.</summary>
public static class Errors
{
    public static Error Validation(string code, string message, IReadOnlyDictionary<string, string[]>? fields = null) =>
        new(code, message, ErrorKind.Validation, fields);

    public static Error Unprocessable(string code, string message, IReadOnlyDictionary<string, string[]>? fields = null) =>
        new(code, message, ErrorKind.Unprocessable, fields);

    public static Error NotFound(string code = "resource.not_found", string message = "The requested resource was not found.") =>
        new(code, message, ErrorKind.NotFound);

    public static Error Forbidden(string code = "access.forbidden", string message = "You do not have permission to do this.") =>
        new(code, message, ErrorKind.Forbidden);

    public static Error Conflict(string code = "resource.conflict", string message = "The request conflicts with the current state of the resource.") =>
        new(code, message, ErrorKind.Conflict);

    public static Error Unauthorized(string code = "auth.unauthorized", string message = "Authentication is required.") =>
        new(code, message, ErrorKind.Unauthorized);

    public static Error PayloadTooLarge(string code = "upload.too_large", string message = "The upload is larger than the allowed size.") =>
        new(code, message, ErrorKind.PayloadTooLarge);

    public static Error PreconditionRequired(string code = "precondition.required", string message = "This request must carry an If-Match header.") =>
        new(code, message, ErrorKind.PreconditionRequired);
}
