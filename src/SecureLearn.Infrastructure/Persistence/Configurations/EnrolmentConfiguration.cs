using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence.Converters;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class EnrolmentConfiguration : IEntityTypeConfiguration<Enrolment>
{
    public void Configure(EntityTypeBuilder<Enrolment> e)
    {
        e.ToTable("enrolments", t =>
            t.HasCheckConstraint("ck_enrolments_status", "status IN ('active','withdrawn','completed')"));

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Status).HasConversion(new LowerCaseEnumConverter<EnrolmentStatus>()).HasMaxLength(10).IsRequired();

        e.HasIndex(x => new { x.StudentId, x.OfferingId }).IsUnique();
        e.HasIndex(x => x.OfferingId);

        e.HasOne<User>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<CourseOffering>().WithMany().HasForeignKey(x => x.OfferingId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.EnrolledBy).OnDelete(DeleteBehavior.Restrict);
    }
}
