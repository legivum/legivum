using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Reading.Infrastructure;

internal sealed class ReadingAttemptConfiguration : IEntityTypeConfiguration<ReadingAttempt>
{
    public void Configure(EntityTypeBuilder<ReadingAttempt> builder)
    {
        builder.ToTable("attempts", "reading", table =>
        {
            table.HasCheckConstraint(
                "ck_reading_attempts_identity",
                "reading_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "(edition_id IS NULL OR edition_id <> '00000000-0000-0000-0000-000000000000'::uuid) AND " +
                "(copy_id IS NULL OR copy_id <> '00000000-0000-0000-0000-000000000000'::uuid)");
            table.HasCheckConstraint(
                "ck_reading_attempts_status",
                "status IN ('Reading', 'Paused', 'Completed', 'Abandoned')");
            table.HasCheckConstraint("ck_reading_attempts_revision", "revision >= 1");
            table.HasCheckConstraint(
                "ck_reading_attempts_progress_sequence",
                "progress_sequence >= 0");
            table.HasCheckConstraint(
                "ck_reading_attempts_dates",
                "(status IN ('Reading', 'Paused') AND finished_on IS NULL AND finished_year IS NULL) OR " +
                "(status IN ('Completed', 'Abandoned') AND (finished_on IS NULL OR finished_year IS NULL))");
            table.HasCheckConstraint(
                "ck_reading_attempts_finished_year",
                "finished_year IS NULL OR (finished_year BETWEEN 1900 AND 9999 AND " +
                "(started_on IS NULL OR date_part('year', started_on) <= finished_year))");
            table.HasCheckConstraint(
                "ck_reading_attempts_date_order",
                "started_on IS NULL OR finished_on IS NULL OR started_on <= finished_on");
            table.HasCheckConstraint("ck_reading_attempts_timestamps", "created_at <= updated_at");
            table.HasCheckConstraint(
                "ck_reading_attempts_trash_timestamp",
                "trashed_at IS NULL OR (created_at <= trashed_at AND trashed_at <= updated_at)");
        });
        builder.HasKey(value => value.Id).HasName("pk_reading_attempts");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.ReadingId).HasColumnName("reading_id");
        builder.Property(value => value.EditionId).HasColumnName("edition_id");
        builder.Property(value => value.CopyId).HasColumnName("copy_id");
        builder.Property(value => value.Status).HasColumnName("status").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.StartedOn).HasColumnName("started_on");
        builder.Property(value => value.FinishedOn).HasColumnName("finished_on");
        builder.Property(value => value.FinishedYear).HasColumnName("finished_year");
        builder.Property(value => value.TrashedAt).HasColumnName("trashed_at");
        builder.Property(value => value.Revision).HasColumnName("revision")
            .HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(value => value.ProgressSequence).HasColumnName("progress_sequence")
            .HasDefaultValue(0L);
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasMany(value => value.Progress).WithOne()
            .HasForeignKey(value => value.AttemptId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_progress_observations_attempts_attempt_id");
        builder.HasIndex(value => value.ReadingId)
            .IsUnique()
            .HasFilter("trashed_at IS NULL AND status IN ('Reading', 'Paused')")
            .HasDatabaseName("ux_reading_attempts_one_open");
        builder.HasIndex(value => new { value.ReadingId, value.CreatedAt, value.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_reading_attempts_reading_created_id_desc");
    }
}
