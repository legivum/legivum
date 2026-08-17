using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Reading.Infrastructure;

internal sealed class ProgressObservationConfiguration : IEntityTypeConfiguration<ProgressObservation>
{
    public void Configure(EntityTypeBuilder<ProgressObservation> builder)
    {
        builder.ToTable("progress_observations", "reading", table =>
        {
            table.HasCheckConstraint(
                "ck_progress_observations_identity",
                "attempt_id <> '00000000-0000-0000-0000-000000000000'::uuid AND ordinal >= 1");
            table.HasCheckConstraint(
                "ck_progress_observations_unit",
                "unit IN ('Page', 'Percent', 'Location', 'Seconds')");
            table.HasCheckConstraint(
                "ck_progress_observations_value",
                "(unit = 'Percent' AND value BETWEEN 0 AND 100) OR " +
                "(unit IN ('Page', 'Location', 'Seconds') AND value BETWEEN 0 AND 100000000 AND value = trunc(value))");
            table.HasCheckConstraint(
                "ck_progress_observations_timestamps",
                "occurred_at <= recorded_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_progress_observations");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.AttemptId).HasColumnName("attempt_id");
        builder.Property(value => value.Ordinal).HasColumnName("ordinal");
        builder.Property(value => value.Unit).HasColumnName("unit").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.Value).HasColumnName("value").HasPrecision(14, 3);
        builder.Property(value => value.OccurredAt).HasColumnName("occurred_at");
        builder.Property(value => value.RecordedAt).HasColumnName("recorded_at");
        builder.HasIndex(value => new { value.AttemptId, value.Ordinal })
            .IsUnique()
            .HasDatabaseName("ux_progress_observations_attempt_ordinal");
        builder.HasIndex(value => new { value.AttemptId, value.RecordedAt, value.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_progress_observations_attempt_recorded_id_desc");
    }
}
