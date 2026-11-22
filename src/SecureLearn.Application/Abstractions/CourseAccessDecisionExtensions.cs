using SecureLearn.Application.Common;

namespace SecureLearn.Application.Abstractions;

public static class CourseAccessDecisionExtensions
{
    /// <summary>
    /// Maps a decision to the <see cref="Error"/> a service returns: null when allowed, NotFound (404) when not linked,
    /// Forbidden (403) when linked but not allowed. The not-linked error is the same one a missing resource produces.
    /// </summary>
    public static Error? ToError(this CourseAccessDecision decision) => decision switch
    {
        CourseAccessDecision.Allowed => null,
        CourseAccessDecision.NotLinked => Errors.NotFound(),
        _ => Errors.Forbidden(),
    };
}
