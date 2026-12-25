using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Reading.Infrastructure;

internal sealed class ReadingSessionConfiguration : IEntityTypeConfiguration<ReadingSession>
{
    public void Configure(EntityTypeBuilder<ReadingSession> builder)
    {
        builder.ToTable("sessions", "reading", table =>
        {
            table.HasCheckConstraint(
                "ck_reading_sessions_identity",
                "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "(reading_id IS NULL OR reading_id <> '00000000-0000-0000-0000-000000000000'::uuid)");
            table.HasCheckConstraint(
                "ck_reading_sessions_time_order",
                "ended_at IS NULL OR ended_at >= started_at");
            table.HasCheckConstraint(
                "ck_reading_sessions_timezone",
                "char_length(time_zone_id) BETWEEN 1 AND 100 AND " +
                "time_zone_id = btrim(time_zone_id) AND " +
                "position(chr(10) in time_zone_id) = 0 AND " +
                "position(chr(13) in time_zone_id) = 0 AND " +
                "utc_offset_minutes BETWEEN -840 AND 840");
            table.HasCheckConstraint(
                "ck_reading_sessions_note",
                "note IS NULL OR char_length(note) BETWEEN 1 AND 2000");
            table.HasCheckConstraint("ck_reading_sessions_source", "source IN ('Web', 'Manual')");
            table.HasCheckConstraint("ck_reading_sessions_revision", "revision >= 1");
            table.HasCheckConstraint(
                "ck_reading_sessions_timestamps",
                "created_at <= updated_at AND updated_at >= started_at");
            table.HasCheckConstraint(
                "ck_reading_sessions_times_known",
                "times_known OR ended_at IS NOT NULL");
            table.HasCheckConstraint(
                "ck_reading_sessions_trash",
                "trashed_at IS NULL OR " +
                "(ended_at IS NOT NULL AND created_at <= trashed_at AND trashed_at <= updated_at)");
        });
        builder.HasKey(value => value.Id).HasName("pk_reading_sessions");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.AccountId).HasColumnName("account_id");
        builder.Property(value => value.ReadingId).HasColumnName("reading_id");
        builder.Property(value => value.StartedAt).HasColumnName("started_at");
        builder.Property(value => value.EndedAt).HasColumnName("ended_at");
        builder.Property(value => value.TimeZoneId).HasColumnName("time_zone_id").HasMaxLength(100);
        builder.Property(value => value.UtcOffsetMinutes).HasColumnName("utc_offset_minutes");
        builder.Property(value => value.Note).HasColumnName("note").HasMaxLength(2_000);
        builder.Property(value => value.Source).HasColumnName("source").HasMaxLength(24).HasConversion<string>();
        builder.Property(value => value.TimesKnown).HasColumnName("times_known")
            .HasDefaultValue(true).HasSentinel(true);
        builder.Property(value => value.TrashedAt).HasColumnName("trashed_at");
        builder.Property(value => value.Revision).HasColumnName("revision")
            .HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasOne<ReadingRecord>().WithMany()
            .HasForeignKey(value => value.ReadingId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_reading_sessions_readings_reading_id");
        builder.HasIndex(value => value.AccountId)
            .IsUnique()
            .HasFilter("ended_at IS NULL")
            .HasDatabaseName("ux_reading_sessions_one_active");
        builder.HasIndex(value => new { value.AccountId, value.StartedAt, value.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_reading_sessions_account_started_id_desc");
        builder.HasIndex(value => new { value.ReadingId, value.StartedAt, value.Id })
            .IsDescending(false, true, true)
            .HasFilter("reading_id IS NOT NULL")
            .HasDatabaseName("ix_reading_sessions_reading_started_id_desc");
    }
}
