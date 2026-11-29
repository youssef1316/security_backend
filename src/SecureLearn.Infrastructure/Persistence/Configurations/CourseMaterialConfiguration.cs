using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class CourseMaterialConfiguration : IEntityTypeConfiguration<CourseMaterial>
{
    public void Configure(EntityTypeBuilder<CourseMaterial> e)
    {
        e.ToTable("course_materials", t =>
        {
            t.HasCheckConstraint("ck_course_materials_size", "size_bytes > 0");
            t.HasCheckConstraint("ck_course_materials_sha256", "sha256 ~ '^[0-9a-f]{64}$'");
            t.HasCheckConstraint("ck_course_materials_week_number", "week_number IS NULL OR week_number >= 1");
        });

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Title).HasMaxLength(CourseMaterial.TitleMaxLength).IsRequired();
        e.Property(x => x.StorageKey).HasMaxLength(CourseMaterial.StorageKeyMaxLength).IsRequired();
        e.Property(x => x.ContentType).HasMaxLength(CourseMaterial.ContentTypeMaxLength).IsRequired();
        e.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength().IsRequired();

        e.HasIndex(x => x.OfferingId);
        e.HasOne<CourseOffering>().WithMany().HasForeignKey(x => x.OfferingId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.UploadedBy).OnDelete(DeleteBehavior.Restrict);
        e.HasQueryFilter(x => x.DeletedAt == null);
    }
}
