using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Reading.Infrastructure;

internal sealed class ReadingRecordConfiguration : IEntityTypeConfiguration<ReadingRecord>
{
    public void Configure(EntityTypeBuilder<ReadingRecord> builder)
    {
        builder.ToTable("readings", "reading", table =>
        {
            table.HasCheckConstraint(
                "ck_readings_identity",
                "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "work_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint(
                "ck_readings_title_snapshot",
                "char_length(title_snapshot) BETWEEN 1 AND 500 AND " +
                "title_snapshot = btrim(title_snapshot) AND " +
                "position(chr(10) in title_snapshot) = 0 AND " +
                "position(chr(13) in title_snapshot) = 0");
            table.HasCheckConstraint("ck_readings_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_readings");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.AccountId).HasColumnName("account_id");
        builder.Property(value => value.WorkId).HasColumnName("work_id");
        builder.Property(value => value.TitleSnapshot).HasColumnName("title_snapshot").HasMaxLength(500);
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasMany(value => value.Attempts).WithOne()
            .HasForeignKey(value => value.ReadingId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_reading_attempts_readings_reading_id");
        builder.HasIndex(value => new { value.AccountId, value.WorkId })
            .IsUnique()
            .HasDatabaseName("ux_readings_account_work");
        builder.HasIndex(value => new { value.AccountId, value.UpdatedAt, value.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_readings_account_updated_id_desc");
    }
}
