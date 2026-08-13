using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class ContributorConfiguration : IEntityTypeConfiguration<Contributor>
{
    public void Configure(EntityTypeBuilder<Contributor> builder)
    {
        builder.ToTable("contributors", "catalog", table =>
        {
            table.HasCheckConstraint("ck_contributors_scope_owner", CatalogConfigurationRules.Scope);
            table.HasCheckConstraint("ck_contributors_provenance", CatalogConfigurationRules.Provenance);
            table.HasCheckConstraint("ck_contributors_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_contributors");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.Scope).HasColumnName("scope").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.OwnerLibraryId).HasColumnName("owner_library_id");
        builder.Property(value => value.ScopeKey).HasColumnName("scope_key");
        builder.Property(value => value.Provenance).HasColumnName("provenance").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasAlternateKey(value => new { value.Id, value.ScopeKey }).HasName("ak_contributors_id_scope_key");
        builder.HasIndex(value => value.OwnerLibraryId).HasFilter("owner_library_id IS NOT NULL").HasDatabaseName("ix_contributors_owner_library_id");
    }
}
