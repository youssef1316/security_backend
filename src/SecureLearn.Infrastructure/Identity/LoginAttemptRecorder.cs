using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Identity;

internal sealed class LoginAttemptRecorder(AppDbContext db, IClientContext client, IClock clock) : ILoginAttemptRecorder
{
    public async Task RecordSuccessAsync(string email, CancellationToken cancellationToken)
    {
        db.LoginAttempts.Add(LoginAttempt.Success(email, client.IpAddress, clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RecordFailureAsync(string email, string reason, CancellationToken cancellationToken)
    {
        db.LoginAttempts.Add(LoginAttempt.Failure(email, client.IpAddress, reason, clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
    }
}
