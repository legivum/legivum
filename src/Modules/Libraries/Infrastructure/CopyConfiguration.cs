using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class CopyConfiguration : IEntityTypeConfiguration<Copy>
{
    public void Configure(EntityTypeBuilder<Copy> builder)
    {
        builder.ToTable("copies", "libraries", table =>
        {
            table.HasCheckConstraint("ck_copies_fingerprint", "octet_length(request_fingerprint) = 32");
            table.HasCheckConstraint("ck_copies_catalog_format", "catalog_format IN ('Print', 'EBook', 'Audiobook')");
            table.HasCheckConstraint("ck_copies_medium", "medium IN ('Physical', 'Digital')");
            table.HasCheckConstraint("ck_copies_state", "state IN ('Active', 'Archived')");
            table.HasCheckConstraint(
                "ck_copies_format_medium",
                "(catalog_format = 'Print' AND medium = 'Physical') OR " +
                "(catalog_format = 'EBook' AND medium = 'Digital') OR " +
                "(catalog_format = 'Audiobook' AND medium IN ('Physical', 'Digital'))");
            table.HasCheckConstraint("ck_copies_timestamps", "created_at <= updated_at");
            table.HasCheckConstraint("ck_copies_revision", "revision >= 1");
            table.HasCheckConstraint(
                "ck_copies_archive_state",
                "state NOT IN ('Active', 'Archived') OR " +
                "(state = 'Active' AND archived_at IS NULL AND archived_by_account_id IS NULL) OR " +
                "(state = 'Archived' AND archived_at IS NOT NULL AND archived_by_account_id IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_copies_binding",
                "binding IS NULL OR (catalog_format = 'Print' AND " +
                "binding IN ('Paperback', 'Hardcover', 'HardcoverWithJacket', 'Leather', 'Spiral'))");
            table.HasCheckConstraint(
                "ck_copies_condition",
                "condition IS NULL OR (char_length(condition) BETWEEN 1 AND 120 AND condition = btrim(condition) AND " +
                "position(chr(10) in condition) = 0 AND position(chr(13) in condition) = 0)");
            table.HasCheckConstraint(
                "ck_copies_acquisition_source",
                "acquisition_source IS NULL OR (char_length(acquisition_source) BETWEEN 1 AND 200 AND acquisition_source = btrim(acquisition_source) AND " +
                "position(chr(10) in acquisition_source) = 0 AND position(chr(13) in acquisition_source) = 0)");
            table.HasCheckConstraint(
                "ck_copies_note",
                "note IS NULL OR char_length(note) BETWEEN 1 AND 2000");
        });
        builder.HasKey(value => value.Id).HasName("pk_copies");
        builder.HasAlternateKey(value => new { value.Id, value.LibraryId })
            .HasName("ak_copies_id_library_id");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.LibraryId).HasColumnName("library_id");
        builder.Property(value => value.CatalogEntryId).HasColumnName("catalog_entry_id");
        builder.Property(value => value.CatalogFormat).HasColumnName("catalog_format").HasMaxLength(16);
        builder.Property(value => value.CreatedByAccountId).HasColumnName("created_by_account_id");
        builder.Property(value => value.CreationRequestId).HasColumnName("creation_request_id");
        builder.Property(value => value.RequestFingerprint).HasColumnName("request_fingerprint").HasMaxLength(32);
        builder.Property(value => value.Medium).HasColumnName("medium").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.State).HasColumnName("state").HasMaxLength(16).HasConversion<string>()
            .HasDefaultValue(CopyState.Active);
        builder.Property(value => value.LocationId).HasColumnName("location_id");
        builder.Property(value => value.Binding).HasColumnName("binding").HasMaxLength(32).HasConversion<string>();
        builder.Property(value => value.Condition).HasColumnName("condition").HasMaxLength(120);
        builder.Property(value => value.AcquiredOn).HasColumnName("acquired_on");
        builder.Property(value => value.AcquisitionSource).HasColumnName("acquisition_source").HasMaxLength(200);
        builder.Property(value => value.Note).HasColumnName("note").HasMaxLength(2_000);
        builder.Property(value => value.HideFromPublic)
            .HasColumnName("hide_from_public")
            .HasDefaultValue(false);
        builder.Property(value => value.ArchivedAt).HasColumnName("archived_at");
        builder.Property(value => value.ArchivedByAccountId).HasColumnName("archived_by_account_id");
        builder.Property(value => value.Revision).HasColumnName("revision")
            .HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasOne<Library>().WithMany()
            .HasForeignKey(value => value.LibraryId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_copies_libraries_library_id");
        builder.HasOne<Location>().WithMany()
            .HasForeignKey(value => new { value.LocationId, value.LibraryId })
            .HasPrincipalKey(value => new { value.Id, value.LibraryId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_copies_locations_location_library");
        builder.HasIndex(value => new { value.CreatedByAccountId, value.CreationRequestId })
            .IsUnique().HasDatabaseName("ux_copies_creator_request");
        builder.HasIndex(value => new { value.CatalogEntryId, value.LibraryId, value.CatalogFormat })
            .HasDatabaseName("ix_copies_catalog_entry_library_format");
        builder.HasIndex(value => new { value.LibraryId, value.CreatedAt, value.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_copies_library_created_id_desc");
        builder.HasIndex(value => new { value.State, value.CreatedAt, value.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_copies_state_created_id_desc");
        builder.HasIndex(value => new { value.LocationId, value.LibraryId })
            .HasDatabaseName("ix_copies_location_library");
        builder.HasIndex(value => value.ArchivedByAccountId)
            .HasDatabaseName("ix_copies_archived_by_account_id");
    }
}
