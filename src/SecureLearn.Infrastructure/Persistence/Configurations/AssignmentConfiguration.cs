using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class AssignmentConfiguration : IEntityTypeConfiguration<Assignment>
{
    public void Configure(EntityTypeBuilder<Assignment> e)
    {
        e.ToTable("assignments", t => t.HasCheckConstraint("ck_assignments_max_mark", "max_mark > 0"));

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Title).HasMaxLength(Assignment.TitleMaxLength).IsRequired();
        e.Property(x => x.Instructions).HasMaxLength(Assignment.InstructionsMaxLength);
        e.Property(x => x.MaxMark).HasPrecision(5, 2);

        e.HasIndex(x => x.OfferingId);
        e.HasOne<CourseOffering>().WithMany().HasForeignKey(x => x.OfferingId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        e.HasQueryFilter(x => x.DeletedAt == null);
    }
}
