using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence.Converters;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class GradeConfiguration : IEntityTypeConfiguration<Grade>
{
    public void Configure(EntityTypeBuilder<Grade> e)
    {
        e.ToTable("grades", t =>
        {
            t.HasCheckConstraint("ck_grades_mark_nonneg", "mark >= 0");
            t.HasCheckConstraint("ck_grades_status", "status IN ('draft','published')");
            // A draft has no publisher/release time; a published grade has both.
            t.HasCheckConstraint("ck_grades_publish_fields",
                "(status = 'draft' AND published_by IS NULL AND released_at IS NULL) OR " +
                "(status = 'published' AND published_by IS NOT NULL AND released_at IS NOT NULL)");
        });

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Mark).HasPrecision(5, 2);
        e.Property(x => x.Feedback).HasMaxLength(Grade.FeedbackMaxLength);
        e.Property(x => x.Status).HasConversion(new LowerCaseEnumConverter<GradeStatus>()).HasMaxLength(10).IsRequired();

        // Npgsql maps a uint row version to PostgreSQL's xmin system column: no extra column is created.
        e.Property(x => x.Version).IsRowVersion();

        e.HasIndex(x => x.SubmissionId).IsUnique();
        e.HasOne<Submission>().WithMany().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.GradedBy).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.PublishedBy).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
