using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence.Converters;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    // Guid.Empty as text, for the CHECK below (global roles use it as the "no offering" marker).
    private const string EmptyGuid = "'00000000-0000-0000-0000-000000000000'";

    public void Configure(EntityTypeBuilder<UserRole> e)
    {
        e.ToTable("user_roles", t =>
        {
            t.HasCheckConstraint("ck_user_roles_scope_type", "scope_type IN ('global','course')");
            t.HasCheckConstraint("ck_user_roles_scope",
                $"(scope_type = 'global' AND scope_id = {EmptyGuid}) OR (scope_type = 'course' AND scope_id <> {EmptyGuid})");
            t.HasCheckConstraint("ck_user_roles_period", "valid_until IS NULL OR valid_until > valid_from");
        });

        // D4: the key includes scope_id so a user can hold the same role on several offerings.
        e.HasKey(x => new { x.UserId, x.RoleId, x.ScopeId });

        e.Property(x => x.ScopeType).HasConversion(new LowerCaseEnumConverter<ScopeType>()).HasMaxLength(10).IsRequired();
        e.Property(x => x.ScopeId).ValueGeneratedNever();
        // Rows created through Identity's UserStore do not set ValidFrom: let the database stamp them.
        e.Property(x => x.ValidFrom).HasDefaultValueSql("now()").IsRequired();

        // scope_id has no foreign key: global rows hold Guid.Empty, which is not an offering. The service checks it.
        e.HasOne<User>().WithMany().HasForeignKey(x => x.AssignedBy).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.ScopeType, x.ScopeId });
    }
}
