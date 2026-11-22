using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> e)
    {
        e.ToTable("user_sessions", t =>
        {
            t.HasCheckConstraint("ck_user_sessions_key_hash", "ticket_key_hash ~ '^[0-9a-f]{64}$'");
            t.HasCheckConstraint("ck_user_sessions_expiry", "expires_at > created_at");
        });

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.TicketKeyHash).HasMaxLength(64).IsFixedLength().IsRequired();
        e.Property(x => x.UserAgent).HasMaxLength(UserSession.UserAgentMaxLength);
        e.Property(x => x.IpAddress).HasColumnType("inet");

        e.HasIndex(x => x.TicketKeyHash).IsUnique();
        e.HasIndex(x => x.UserId);

        // S11: the unusual-session-IP incident and the access report read the sessions created inside a time window.
        e.HasIndex(x => x.CreatedAt);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
