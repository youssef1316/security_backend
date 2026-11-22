using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> e)
    {
        e.ToTable("audit_logs");

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).UseIdentityAlwaysColumn();
        e.Property(x => x.Action).HasMaxLength(AuditLog.ActionMaxLength).IsRequired();
        e.Property(x => x.EntityType).HasMaxLength(AuditLog.EntityTypeMaxLength);
        e.Property(x => x.EntityId).HasMaxLength(AuditLog.EntityIdMaxLength);
        e.Property(x => x.CorrelationId).HasMaxLength(AuditLog.CorrelationIdMaxLength);
        e.Property(x => x.OldValues).HasColumnType("jsonb");
        e.Property(x => x.NewValues).HasColumnType("jsonb");
        e.Property(x => x.IpAddress).HasColumnType("inet");

        // Indexes for the System Admin reports (time window, per user, per action).
        e.HasIndex(x => x.OccurredAt);
        e.HasIndex(x => x.UserId);
        e.HasIndex(x => new { x.Action, x.OccurredAt });

        // The ONE exception to RESTRICT: if a user row ever disappears, keep the audit row and blank the user.
        e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
    }
}
