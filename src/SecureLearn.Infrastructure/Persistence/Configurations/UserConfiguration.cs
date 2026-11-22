using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> e)
    {
        e.ToTable("users", t =>
        {
            t.HasCheckConstraint("ck_users_access_failed_count", "access_failed_count >= 0");
            // A temporary-password expiry only makes sense while the password is temporary (D61).
            t.HasCheckConstraint("ck_users_temp_password_expiry", "temp_password_expires_at IS NULL OR must_change_password");
        });

        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.FullName).HasMaxLength(User.FullNameMaxLength).IsRequired();
        e.Property(x => x.UniversityId).HasMaxLength(User.UniversityIdMaxLength);
        e.Property(x => x.IsActive).IsRequired();
        e.Property(x => x.MustChangePassword).HasDefaultValue(false).IsRequired();
        e.Property(x => x.TempPasswordExpiresAt); // timestamptz, nullable
        e.Property(x => x.CreatedAt).IsRequired();
        e.Property(x => x.UpdatedAt).IsRequired();

        // Identity's own columns: keep its 256 limit but give the indexes snake_case names. Email is unique at the
        // database level too, so two parallel sign-ups cannot slip past UserManager's check.
        e.Property(x => x.Email).HasMaxLength(User.EmailMaxLength);
        e.HasIndex(x => x.NormalizedUserName).HasDatabaseName("ix_users_normalized_user_name").IsUnique();
        e.HasIndex(x => x.NormalizedEmail).HasDatabaseName("ix_users_normalized_email").IsUnique();
        e.HasIndex(x => x.UniversityId).IsUnique();

        e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);

        e.HasQueryFilter(x => x.DeletedAt == null);
    }
}
