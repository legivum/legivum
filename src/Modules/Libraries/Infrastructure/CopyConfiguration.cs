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
            table.HasCheckConstraint("ck_copies_state", "state = 'Active'");
            table.HasCheckConstraint(
                "ck_copies_format_medium",
                "(catalog_format = 'Print' AND medium = 'Physical') OR " +
                "(catalog_format = 'EBook' AND medium = 'Digital') OR " +
                "(catalog_format = 'Audiobook' AND medium IN ('Physical', 'Digital'))");
            table.HasCheckConstraint("ck_copies_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_copies");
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
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasOne<Library>().WithMany()
            .HasForeignKey(value => value.LibraryId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_copies_libraries_library_id");
        builder.HasIndex(value => new { value.CreatedByAccountId, value.CreationRequestId })
            .IsUnique().HasDatabaseName("ux_copies_creator_request");
        builder.HasIndex(value => new { value.CatalogEntryId, value.LibraryId, value.CatalogFormat })
            .HasDatabaseName("ix_copies_catalog_entry_library_format");
        builder.HasIndex(value => new { value.LibraryId, value.CreatedAt, value.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_copies_library_created_id_desc");
    }
}
