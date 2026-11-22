using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class SubmissionConfiguration : IEntityTypeConfiguration<Submission>
{
    public void Configure(EntityTypeBuilder<Submission> e)
    {
        e.ToTable("submissions", t =>
        {
            t.HasCheckConstraint("ck_submissions_attempt_no", "attempt_no >= 1");
            t.HasCheckConstraint("ck_submissions_size", "size_bytes > 0");
            t.HasCheckConstraint("ck_submissions_sha256", "sha256 ~ '^[0-9a-f]{64}$'");
        });

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.AttemptNo).HasDefaultValue(1);
        e.Property(x => x.StorageKey).HasMaxLength(Submission.StorageKeyMaxLength).IsRequired();
        e.Property(x => x.OriginalFilename).HasMaxLength(Submission.OriginalFilenameMaxLength).IsRequired();
        e.Property(x => x.ContentType).HasMaxLength(Submission.ContentTypeMaxLength).IsRequired();
        e.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength().IsRequired();

        e.HasIndex(x => new { x.AssignmentId, x.StudentId, x.AttemptNo }).IsUnique();
        e.HasIndex(x => x.StudentId);
        e.HasOne<Assignment>().WithMany().HasForeignKey(x => x.AssignmentId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
    }
}
