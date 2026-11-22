namespace SecureLearn.Application.Common;

/// <summary>
/// An expected failure returned by a service (never thrown). <see cref="Code"/> is a stable key such as
/// <c>grade.not_found</c>; <see cref="Message"/> is safe to show to the client (no internals, no user data).
/// <see cref="Fields"/> holds per-field messages for validation errors only.
/// </summary>
public sealed record Error(
    string Code,
    string Message,
    ErrorKind Kind,
    IReadOnlyDictionary<string, string[]>? Fields = null);
