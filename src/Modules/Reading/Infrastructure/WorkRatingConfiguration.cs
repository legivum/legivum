using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Reading.Infrastructure;

internal sealed class WorkRatingConfiguration : IEntityTypeConfiguration<WorkRating>
{
    public void Configure(EntityTypeBuilder<WorkRating> builder)
    {
        builder.ToTable("ratings", "reading", table =>
        {
            table.HasCheckConstraint(
                "ck_reading_ratings_identity",
                "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "work_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint(
                "ck_reading_ratings_quarter_stars",
                "quarter_stars BETWEEN 1 AND 20");
            table.HasCheckConstraint("ck_reading_ratings_revision", "revision >= 1");
            table.HasCheckConstraint("ck_reading_ratings_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_reading_ratings");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.AccountId).HasColumnName("account_id");
        builder.Property(value => value.WorkId).HasColumnName("work_id");
        builder.Property(value => value.QuarterStars).HasColumnName("quarter_stars");
        builder.Property(value => value.Revision).HasColumnName("revision")
            .HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasIndex(value => new { value.AccountId, value.WorkId })
            .IsUnique()
            .HasDatabaseName("ux_reading_ratings_account_work");
    }
}
