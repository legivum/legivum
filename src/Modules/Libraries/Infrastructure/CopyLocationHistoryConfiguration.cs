using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class CopyLocationHistoryConfiguration :
    IEntityTypeConfiguration<CopyLocationHistory>
{
    public void Configure(EntityTypeBuilder<CopyLocationHistory> builder)
    {
        builder.ToTable("copy_location_history", "libraries", table =>
        {
            table.HasCheckConstraint(
                "ck_copy_location_history_changed",
                "previous_location_id IS DISTINCT FROM new_location_id");
            table.HasCheckConstraint(
                "ck_copy_location_history_revision",
                "copy_revision >= 2");
        });
        builder.HasKey(value => value.Id).HasName("pk_copy_location_history");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.CopyId).HasColumnName("copy_id");
        builder.Property(value => value.LibraryId).HasColumnName("library_id");
        builder.Property(value => value.PreviousLocationId).HasColumnName("previous_location_id");
        builder.Property(value => value.NewLocationId).HasColumnName("new_location_id");
        builder.Property(value => value.MovedByAccountId).HasColumnName("moved_by_account_id");
        builder.Property(value => value.CopyRevision).HasColumnName("copy_revision");
        builder.Property(value => value.MovedAt).HasColumnName("moved_at");
        builder.HasOne<Copy>().WithMany()
            .HasForeignKey(value => new { value.CopyId, value.LibraryId })
            .HasPrincipalKey(value => new { value.Id, value.LibraryId })
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_copy_location_history_copies_copy_library");
        builder.HasOne<Location>().WithMany()
            .HasForeignKey(value => new { value.PreviousLocationId, value.LibraryId })
            .HasPrincipalKey(value => new { value.Id, value.LibraryId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_copy_location_history_previous_location_library");
        builder.HasOne<Location>().WithMany()
            .HasForeignKey(value => new { value.NewLocationId, value.LibraryId })
            .HasPrincipalKey(value => new { value.Id, value.LibraryId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_copy_location_history_new_location_library");
        builder.HasIndex(value => new { value.CopyId, value.LibraryId, value.MovedAt, value.Id })
            .IsDescending(false, false, true, true)
            .HasDatabaseName("ix_copy_location_history_copy_moved_desc");
        builder.HasIndex(value => new { value.PreviousLocationId, value.LibraryId })
            .HasDatabaseName("ix_copy_location_history_previous_location_library");
        builder.HasIndex(value => new { value.NewLocationId, value.LibraryId })
            .HasDatabaseName("ix_copy_location_history_new_location_library");
        builder.HasIndex(value => value.MovedByAccountId)
            .HasDatabaseName("ix_copy_location_history_moved_by_account_id");
    }
}
