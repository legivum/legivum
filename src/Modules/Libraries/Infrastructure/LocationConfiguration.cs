using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> builder)
    {
        builder.ToTable("locations", "libraries", table =>
        {
            table.HasCheckConstraint(
                "ck_locations_parent_depth",
                "(depth = 0 AND parent_location_id IS NULL) OR " +
                $"(depth BETWEEN 1 AND {Location.MaximumDepth} AND parent_location_id IS NOT NULL)");
            table.HasCheckConstraint("ck_locations_sort_order", "sort_order >= 0");
            table.HasCheckConstraint(
                "ck_locations_fingerprint",
                "octet_length(request_fingerprint) = 32");
            table.HasCheckConstraint("ck_locations_timestamps", "created_at <= updated_at");
            table.HasCheckConstraint(
                "ck_locations_name",
                "char_length(name) BETWEEN 1 AND 120 AND name = btrim(name) AND " +
                "position(chr(10) in name) = 0 AND position(chr(13) in name) = 0");
            table.HasCheckConstraint(
                "ck_locations_type",
                "type IS NULL OR (char_length(type) BETWEEN 1 AND 40 AND type = btrim(type) AND " +
                "position(chr(10) in type) = 0 AND position(chr(13) in type) = 0)");
        });
        builder.HasKey(value => value.Id).HasName("pk_locations");
        builder.HasAlternateKey(value => new { value.Id, value.LibraryId })
            .HasName("ak_locations_id_library_id");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.LibraryId).HasColumnName("library_id");
        builder.Property(value => value.ParentLocationId).HasColumnName("parent_location_id");
        builder.Property(value => value.Name).HasColumnName("name").HasMaxLength(120);
        builder.Property(value => value.Type).HasColumnName("type").HasMaxLength(40);
        builder.Property(value => value.Description).HasColumnName("description").HasMaxLength(2_000);
        builder.Property(value => value.Depth).HasColumnName("depth");
        builder.Property(value => value.SortOrder).HasColumnName("sort_order");
        builder.Property(value => value.CreatedByAccountId).HasColumnName("created_by_account_id");
        builder.Property(value => value.CreationRequestId).HasColumnName("creation_request_id");
        builder.Property(value => value.RequestFingerprint).HasColumnName("request_fingerprint").HasMaxLength(32);
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasOne<Library>().WithMany()
            .HasForeignKey(value => value.LibraryId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_locations_libraries_library_id");
        builder.HasOne<Location>().WithMany()
            .HasForeignKey(value => new { value.ParentLocationId, value.LibraryId })
            .HasPrincipalKey(value => new { value.Id, value.LibraryId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_locations_parent_library");
        builder.HasIndex(value => new
        {
            value.LibraryId,
            value.ParentLocationId,
            value.SortOrder,
            value.Name,
            value.Id,
        }).HasDatabaseName("ix_locations_library_parent_order");
        builder.HasIndex(value => new { value.ParentLocationId, value.LibraryId })
            .HasDatabaseName("ix_locations_parent_library");
        builder.HasIndex(value => value.CreatedByAccountId)
            .HasDatabaseName("ix_locations_created_by_account_id");
        builder.HasIndex(value => new { value.CreatedByAccountId, value.CreationRequestId })
            .IsUnique()
            .HasDatabaseName("ux_locations_creator_request");
    }
}
