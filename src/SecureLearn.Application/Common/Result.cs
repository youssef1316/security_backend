namespace SecureLearn.Application.Common;

/// <summary>
/// The outcome of a use case that returns no value. Services return a Result for expected failures
/// (not found, forbidden, ...) instead of throwing. A default(Result) counts as success.
/// </summary>
public readonly record struct Result(Error? Error)
{
    public bool IsSuccess => Error is null;

    public static Result Ok() => new(default(Error));

    public static Result Fail(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }
}
