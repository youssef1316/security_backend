using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class CourseOfferingConfiguration : IEntityTypeConfiguration<CourseOffering>
{
    public void Configure(EntityTypeBuilder<CourseOffering> e)
    {
        e.ToTable("course_offerings", t =>
        {
            t.HasCheckConstraint("ck_course_offerings_dates", "end_date >= start_date");
            t.HasCheckConstraint("ck_course_offerings_academic_year", "academic_year ~ '^[0-9]{4}/[0-9]{2}$'");
        });

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.AcademicYear).HasMaxLength(CourseOffering.AcademicYearLength).IsFixedLength().IsRequired();
        e.Property(x => x.Term).HasMaxLength(CourseOffering.TermMaxLength).IsRequired();
        e.Property(x => x.StartDate).HasColumnType("date");
        e.Property(x => x.EndDate).HasColumnType("date");

        e.HasIndex(x => new { x.CourseId, x.AcademicYear, x.Term }).IsUnique();
        e.HasIndex(x => x.CourseDirectorId);

        e.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.CourseDirectorId).OnDelete(DeleteBehavior.Restrict);
    }
}
