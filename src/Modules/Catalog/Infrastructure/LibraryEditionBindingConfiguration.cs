using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class LibraryEditionBindingConfiguration : IEntityTypeConfiguration<LibraryEditionBinding>
{
    public void Configure(EntityTypeBuilder<LibraryEditionBinding> builder)
    {
        builder.ToTable("library_editions", "catalog", table =>
        {
            table.HasCheckConstraint("ck_library_editions_scope", "edition_scope_key = '00000000-0000-0000-0000-000000000000'::uuid OR edition_scope_key = library_id");
            table.HasCheckConstraint("ck_library_editions_revision", "revision > 0");
        });
        builder.HasKey(value => value.Id).HasName("pk_library_editions");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.LibraryId).HasColumnName("library_id");
        builder.Property(value => value.EditionId).HasColumnName("edition_id");
        builder.Property(value => value.EditionScopeKey).HasColumnName("edition_scope_key");
        builder.Property(value => value.EditionFormat).HasColumnName("edition_format").HasMaxLength(16);
        builder.Property(value => value.Revision)
            .HasColumnName("revision")
            .HasDefaultValue(1L)
            .IsConcurrencyToken();
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.HasAlternateKey(value => new { value.Id, value.LibraryId }).HasName("ak_library_editions_id_library_id");
        builder.HasAlternateKey(value => new { value.Id, value.LibraryId, value.EditionFormat }).HasName("ak_library_editions_id_library_id_format");
        builder.HasOne<Edition>().WithMany()
            .HasForeignKey(value => new { value.EditionId, value.EditionScopeKey, value.EditionFormat })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey, value.Format })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_library_editions_editions_edition_scope_format");
        builder.HasIndex(value => new { value.LibraryId, value.EditionId }).IsUnique()
            .HasDatabaseName("ux_library_editions_library_edition");
        builder.HasIndex(value => new { value.EditionId, value.EditionScopeKey, value.EditionFormat })
            .HasDatabaseName("ix_library_editions_edition_scope_format");
    }
}
