using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class LoginAttemptConfiguration : IEntityTypeConfiguration<LoginAttempt>
{
    public void Configure(EntityTypeBuilder<LoginAttempt> e)
    {
        e.ToTable("login_attempts");

        e.HasKey(x => x.Id);
        // ALWAYS identity: even INSERT cannot choose an id, so rows cannot be overwritten by id.
        e.Property(x => x.Id).UseIdentityAlwaysColumn();
        e.Property(x => x.NormalizedEmail).HasMaxLength(LoginAttempt.NormalizedEmailMaxLength).IsRequired();
        e.Property(x => x.FailureReason).HasMaxLength(LoginAttempt.FailureReasonMaxLength);
        e.Property(x => x.IpAddress).HasColumnType("inet");

        // Deliberately NO foreign key: attempts against unknown emails must be stored too.
        // These indexes serve the "failed logins per email / per IP in a time window" incident queries.
        e.HasIndex(x => new { x.NormalizedEmail, x.AttemptedAt });
        e.HasIndex(x => new { x.IpAddress, x.AttemptedAt });

        // S11: the login-attempts report and the lockout incidents read a time window with no email or IP filter.
        e.HasIndex(x => x.AttemptedAt);
    }
}
