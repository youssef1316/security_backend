namespace SecureLearn.Application.Abstractions;

/// <summary>Writes one <c>login_attempts</c> row per sign-in try. The submitted password is never passed in.</summary>
public interface ILoginAttemptRecorder
{
    Task RecordSuccessAsync(string email, CancellationToken cancellationToken);

    /// <param name="reason">One of <c>unknown_user</c>, <c>bad_password</c>, <c>locked_out</c>, <c>inactive</c>.</param>
    Task RecordFailureAsync(string email, string reason, CancellationToken cancellationToken);
}
