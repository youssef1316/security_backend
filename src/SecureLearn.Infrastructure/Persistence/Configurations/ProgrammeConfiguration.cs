using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Persistence.Configurations;

internal sealed class ProgrammeConfiguration : IEntityTypeConfiguration<Programme>
{
    public void Configure(EntityTypeBuilder<Programme> e)
    {
        e.ToTable("programmes", t => t.HasCheckConstraint("ck_programmes_level", "level IN ('UG','PGT','PGR')"));

        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Code).HasMaxLength(Programme.CodeMaxLength).IsRequired();
        e.Property(x => x.Name).HasMaxLength(Programme.NameMaxLength).IsRequired();
        // Stored exactly as named (UG / PGT / PGR), unlike the lower-case enums.
        e.Property(x => x.Level).HasConversion<string>().HasMaxLength(3).IsRequired();
        e.HasIndex(x => x.Code).IsUnique();
        e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        e.HasQueryFilter(x => x.DeletedAt == null);
    }
}
