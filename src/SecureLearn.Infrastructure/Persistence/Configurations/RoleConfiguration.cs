using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> e)
    {
        e.ToTable("roles");

        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Description).HasMaxLength(Role.DescriptionMaxLength).IsRequired();
        e.Property(x => x.IsPrivileged).IsRequired();
        e.HasIndex(x => x.NormalizedName).HasDatabaseName("ix_roles_normalized_name").IsUnique();
    }
}
