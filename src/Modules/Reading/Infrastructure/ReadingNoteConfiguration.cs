using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Reading.Infrastructure;

internal sealed class ReadingNoteConfiguration : IEntityTypeConfiguration<ReadingNote>
{
    public void Configure(EntityTypeBuilder<ReadingNote> builder)
    {
        builder.ToTable("notes", "reading", table =>
        {
            table.HasCheckConstraint(
                "ck_reading_notes_identity",
                "id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "work_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint(
                "ck_reading_notes_title_snapshot",
                "char_length(title_snapshot) BETWEEN 1 AND 500");
            table.HasCheckConstraint(
                "ck_reading_notes_content",
                "(quote IS NOT NULL OR text IS NOT NULL) AND " +
                "(quote IS NULL OR char_length(quote) BETWEEN 1 AND 5000) AND " +
                "(text IS NULL OR char_length(text) BETWEEN 1 AND 10000)");
            table.HasCheckConstraint(
                "ck_reading_notes_page",
                "page IS NULL OR page BETWEEN 1 AND 100000");
            table.HasCheckConstraint("ck_reading_notes_revision", "revision >= 1");
            table.HasCheckConstraint("ck_reading_notes_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_reading_notes");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.AccountId).HasColumnName("account_id");
        builder.Property(value => value.WorkId).HasColumnName("work_id");
        builder.Property(value => value.TitleSnapshot).HasColumnName("title_snapshot").HasMaxLength(500);
        builder.Property(value => value.Quote).HasColumnName("quote").HasMaxLength(ReadingNote.MaximumQuoteLength);
        builder.Property(value => value.Text).HasColumnName("text").HasMaxLength(ReadingNote.MaximumTextLength);
        builder.Property(value => value.Page).HasColumnName("page");
        builder.Property(value => value.SearchText).HasColumnName("search_text");
        builder.Property(value => value.Revision).HasColumnName("revision")
            .HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasIndex(value => new { value.AccountId, value.WorkId })
            .HasDatabaseName("ix_reading_notes_account_work");
        builder.HasIndex(value => new { value.AccountId, value.CreatedAt, value.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_reading_notes_account_created");
    }
}
