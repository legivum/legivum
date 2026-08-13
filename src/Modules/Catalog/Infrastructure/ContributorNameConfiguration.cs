using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class ContributorNameConfiguration : IEntityTypeConfiguration<ContributorName>
{
    public void Configure(EntityTypeBuilder<ContributorName> builder)
    {
        builder.ToTable("contributor_names", "catalog", table =>
        {
            table.HasCheckConstraint("ck_contributor_names_display_name", "char_length(display_name) BETWEEN 1 AND 300 AND display_name !~ E'[\\r\\n]'");
            table.HasCheckConstraint("ck_contributor_names_language", CatalogConfigurationRules.Language("language"));
            table.HasCheckConstraint("ck_contributor_names_script", "script IS NULL OR (char_length(script) BETWEEN 1 AND 8 AND script ~ '^[A-Za-z]+$')");
            table.HasCheckConstraint("ck_contributor_names_position", "position BETWEEN 0 AND 15");
        });
        builder.HasKey(value => value.Id).HasName("pk_contributor_names");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.ContributorId).HasColumnName("contributor_id");
        builder.Property(value => value.ScopeKey).HasColumnName("scope_key");
        builder.Property(value => value.DisplayName).HasColumnName("display_name").HasMaxLength(300);
        builder.Property(value => value.Language).HasColumnName("language").HasMaxLength(35);
        builder.Property(value => value.Script).HasColumnName("script").HasMaxLength(8);
        builder.Property(value => value.IsPreferred).HasColumnName("is_preferred");
        builder.Property(value => value.Position).HasColumnName("position");
        builder.HasOne<Contributor>().WithMany(value => value.Names)
            .HasForeignKey(value => new { value.ContributorId, value.ScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_contributor_names_contributors_contributor_scope");
        builder.HasIndex(value => new { value.ContributorId, value.Position }).IsUnique()
            .HasDatabaseName("ux_contributor_names_contributor_position");
        builder.HasIndex(value => new { value.ContributorId, value.ScopeKey })
            .HasDatabaseName("ix_contributor_names_contributor_scope");
        builder.HasIndex(value => value.ContributorId).IsUnique().HasFilter("is_preferred")
            .HasDatabaseName("ux_contributor_names_preferred");
    }
}
