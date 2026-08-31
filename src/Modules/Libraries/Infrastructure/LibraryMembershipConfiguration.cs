using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class LibraryMembershipConfiguration : IEntityTypeConfiguration<LibraryMembership>
{
    public void Configure(EntityTypeBuilder<LibraryMembership> builder)
    {
        builder.ToTable("library_memberships", "libraries", table =>
        {
            table.HasCheckConstraint(
                "ck_library_memberships_role",
                "role IN ('Owner', 'Admin', 'Editor', 'Viewer')");
            table.HasCheckConstraint(
                "ck_library_memberships_sync_version",
                "sync_version >= 0");
        });
        builder.HasKey(membership => new
        {
            membership.LibraryId,
            membership.AccountId,
        })
            .HasName("pk_library_memberships");
        builder.Property(membership => membership.LibraryId)
            .HasColumnName("library_id")
            .ValueGeneratedNever();
        builder.Property(membership => membership.AccountId)
            .HasColumnName("account_id")
            .ValueGeneratedNever();
        builder.Property(membership => membership.Role)
            .HasColumnName("role")
            .HasMaxLength(16)
            .HasConversion<string>()
            .IsRequired();
        builder.Property(membership => membership.JoinedAt)
            .HasColumnName("joined_at");
        builder.Property(membership => membership.SyncVersion)
            .HasColumnName("sync_version")
            .HasDefaultValue(0L);
        builder.HasOne<Library>()
            .WithMany()
            .HasForeignKey(membership => membership.LibraryId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_library_memberships_libraries_library_id");
        builder.HasIndex(membership => membership.LibraryId)
            .IsUnique()
            .HasFilter("role = 'Owner'")
            .HasDatabaseName("ux_library_memberships_owner");
        builder.HasIndex(membership => new
        {
            membership.AccountId,
            membership.JoinedAt,
            membership.LibraryId,
        })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_library_memberships_account_cursor");
        builder.HasIndex(membership => new
        {
            membership.AccountId,
            membership.LibraryId,
        })
            .IncludeProperties(membership => membership.SyncVersion)
            .HasDatabaseName("ix_library_memberships_account_baseline_keyset");
    }
}
