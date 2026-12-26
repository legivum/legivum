using Legivum.Modules.Planning.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Planning.Infrastructure;

internal sealed class BookListEntryConfiguration : IEntityTypeConfiguration<BookListEntry>
{
    public void Configure(EntityTypeBuilder<BookListEntry> builder)
    {
        builder.ToTable("list_entries", "planning", table =>
        {
            table.HasCheckConstraint(
                "ck_list_entries_identity",
                "(work_id IS NULL OR work_id <> '00000000-0000-0000-0000-000000000000'::uuid) AND " +
                "creation_request_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "octet_length(creation_fingerprint) = 32");
            table.HasCheckConstraint(
                "ck_list_entries_title",
                "char_length(title) BETWEEN 1 AND 500 AND title = btrim(title) AND title !~ E'[\\r\\n]'");
            table.HasCheckConstraint(
                "ck_list_entries_author",
                "author IS NULL OR (char_length(author) BETWEEN 1 AND 300 AND author = btrim(author) AND author !~ E'[\\r\\n]')");
            table.HasCheckConstraint(
                "ck_list_entries_note",
                "note IS NULL OR char_length(note) BETWEEN 1 AND 500");
            table.HasCheckConstraint("ck_list_entries_position", "position >= 1");
            table.HasCheckConstraint(
                "ck_list_entries_declined_works",
                "cardinality(declined_work_ids) <= 50");
            table.HasCheckConstraint(
                "ck_list_entries_taken_off",
                "(taken_off_at IS NULL AND taken_off_reason IS NULL AND finished_attempt_id IS NULL) OR " +
                "(taken_off_at IS NOT NULL AND taken_off_reason = 'Removed' AND finished_attempt_id IS NULL) OR " +
                "(taken_off_at IS NOT NULL AND taken_off_reason = 'Finished' AND finished_attempt_id IS NOT NULL)");
            table.HasCheckConstraint("ck_list_entries_revision", "revision >= 1");
            table.HasCheckConstraint("ck_list_entries_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_list_entries");
        builder.Ignore(value => value.IsListed);
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.ListId).HasColumnName("list_id");
        builder.Property(value => value.WorkId).HasColumnName("work_id");
        builder.Property(value => value.Title).HasColumnName("title").HasMaxLength(PlanningText.MaximumTitleLength);
        builder.Property(value => value.Author).HasColumnName("author").HasMaxLength(PlanningText.MaximumAuthorLength);
        builder.Property(value => value.Note).HasColumnName("note").HasMaxLength(PlanningText.MaximumNoteLength);
        builder.Property(value => value.Position).HasColumnName("position");
        builder.Property(value => value.DeclinedWorkIds).HasColumnName("declined_work_ids").HasColumnType("uuid[]");
        builder.Property(value => value.TakenOffAt).HasColumnName("taken_off_at");
        builder.Property(value => value.TakenOffReason).HasColumnName("taken_off_reason")
            .HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.FinishedAttemptId).HasColumnName("finished_attempt_id");
        builder.Property(value => value.CreationRequestId).HasColumnName("creation_request_id");
        builder.Property(value => value.CreationFingerprint).HasColumnName("creation_fingerprint");
        builder.Property(value => value.Revision).HasColumnName("revision")
            .HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasIndex(value => new { value.ListId, value.WorkId })
            .IsUnique()
            .HasFilter("work_id IS NOT NULL AND taken_off_at IS NULL")
            .HasDatabaseName("ux_list_entries_list_work");
        builder.HasIndex(value => new { value.ListId, value.CreationRequestId })
            .IsUnique()
            .HasDatabaseName("ux_list_entries_list_creation_request");
        builder.HasIndex(value => new { value.ListId, value.Position, value.Id })
            .HasFilter("taken_off_at IS NULL")
            .HasDatabaseName("ix_list_entries_list_position");
        builder.HasIndex(value => new { value.ListId, value.TakenOffAt })
            .HasFilter("taken_off_at IS NOT NULL")
            .HasDatabaseName("ix_list_entries_list_taken_off");
    }
}
