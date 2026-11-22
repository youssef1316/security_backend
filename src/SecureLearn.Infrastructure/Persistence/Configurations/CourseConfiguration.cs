using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class CourseConfiguration : IEntityTypeConfiguration<Course>
{
    public void Configure(EntityTypeBuilder<Course> e)
    {
        e.ToTable("courses", t => t.HasCheckConstraint("ck_courses_credits", "credits BETWEEN 1 AND 120"));

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Code).HasMaxLength(Course.CodeMaxLength).IsRequired();
        e.Property(x => x.Title).HasMaxLength(Course.TitleMaxLength).IsRequired();
        e.Property(x => x.Credits).HasColumnType("smallint");
        e.Property(x => x.Description).HasMaxLength(Course.DescriptionMaxLength);
        e.HasIndex(x => x.Code).IsUnique();

        e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Programme>().WithMany().HasForeignKey(x => x.ProgrammeId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        e.HasQueryFilter(x => x.DeletedAt == null);
    }
}
