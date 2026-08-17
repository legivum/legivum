using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class EditionIdentifierConfiguration : IEntityTypeConfiguration<EditionIdentifier>
{
    public void Configure(EntityTypeBuilder<EditionIdentifier> builder)
    {
        builder.ToTable("edition_identifiers", "catalog", table =>
        {
            table.HasCheckConstraint("ck_edition_identifiers_type_value", CatalogConfigurationRules.Isbn);
        });
        builder.HasKey(value => new { value.EditionId, value.Type, value.Value }).HasName("pk_edition_identifiers");
        builder.Property(value => value.EditionId).HasColumnName("edition_id");
        builder.Property(value => value.ScopeKey).HasColumnName("scope_key");
        builder.Property(value => value.Type).HasColumnName("type").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.Value).HasColumnName("value").HasMaxLength(13);
        builder.HasOne<Edition>().WithMany()
            .HasForeignKey(value => new { value.EditionId, value.ScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_edition_identifiers_editions_edition_scope");
        builder.HasIndex(value => new { value.EditionId, value.ScopeKey })
            .HasDatabaseName("ix_edition_identifiers_edition_scope");
        builder.HasIndex(value => new { value.ScopeKey, value.Value, value.EditionId })
            .HasDatabaseName("ix_edition_identifiers_shared_value");
    }
}
