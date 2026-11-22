using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> e)
    {
        e.ToTable("departments");

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Code).HasMaxLength(Department.CodeMaxLength).IsRequired();
        e.Property(x => x.Name).HasMaxLength(Department.NameMaxLength).IsRequired();
        e.Property(x => x.Faculty).HasMaxLength(Department.FacultyMaxLength).IsRequired();
        e.HasIndex(x => x.Code).IsUnique();
        e.HasQueryFilter(x => x.DeletedAt == null);
    }
}
