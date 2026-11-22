namespace SecureLearn.Domain.Exceptions;

/// <summary>
/// Thrown when a business rule is broken (e.g. a mark above the maximum).
/// <see cref="Code"/> is a stable, machine-readable key such as <c>grade.mark_out_of_range</c>;
/// the web layer turns it into a generic 400 response (never the exception text).
/// </summary>
public sealed class DomainException : Exception
{
    public DomainException(string code)
        : base(code)
    {
        Code = code;
    }

    public DomainException()
        : this("domain.error")
    {
    }

    public DomainException(string code, Exception innerException)
        : base(code, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}
