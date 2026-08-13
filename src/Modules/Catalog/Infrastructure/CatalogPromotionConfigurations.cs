using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogWorkPromotionConfiguration : IEntityTypeConfiguration<CatalogWorkPromotion>
{
    public void Configure(EntityTypeBuilder<CatalogWorkPromotion> builder)
    {
        builder.ToTable("work_promotions", "catalog", table =>
        {
            table.HasCheckConstraint("ck_work_promotions_scopes", "local_scope_key <> '00000000-0000-0000-0000-000000000000'::uuid AND shared_scope_key = '00000000-0000-0000-0000-000000000000'::uuid AND local_work_id <> shared_work_id");
        });
        builder.HasKey(value => value.LocalWorkId).HasName("pk_work_promotions");
        builder.Property(value => value.LocalWorkId).HasColumnName("local_work_id").ValueGeneratedNever();
        builder.Property(value => value.LocalScopeKey).HasColumnName("local_scope_key");
        builder.Property(value => value.SharedWorkId).HasColumnName("shared_work_id");
        builder.Property(value => value.SharedScopeKey).HasColumnName("shared_scope_key");
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.HasAlternateKey(value => new { value.LocalWorkId, value.SharedWorkId })
            .HasName("ak_work_promotions_local_shared");
        builder.HasOne<Work>().WithMany()
            .HasForeignKey(value => new { value.LocalWorkId, value.LocalScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_work_promotions_works_local_scope");
        builder.HasOne<Work>().WithMany()
            .HasForeignKey(value => new { value.SharedWorkId, value.SharedScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_work_promotions_works_shared_scope");
        builder.HasIndex(value => value.SharedWorkId).IsUnique()
            .HasDatabaseName("ux_work_promotions_shared_work");
        builder.HasIndex(value => new { value.LocalWorkId, value.LocalScopeKey })
            .HasDatabaseName("ix_work_promotions_local_scope");
        builder.HasIndex(value => new { value.SharedWorkId, value.SharedScopeKey })
            .HasDatabaseName("ix_work_promotions_shared_scope");
    }
}

internal sealed class CatalogEditionPromotionConfiguration : IEntityTypeConfiguration<CatalogEditionPromotion>
{
    public void Configure(EntityTypeBuilder<CatalogEditionPromotion> builder)
    {
        builder.ToTable("edition_promotions", "catalog", table =>
        {
            table.HasCheckConstraint("ck_edition_promotions_scopes", "local_scope_key <> '00000000-0000-0000-0000-000000000000'::uuid AND shared_scope_key = '00000000-0000-0000-0000-000000000000'::uuid AND local_edition_id <> shared_edition_id");
        });
        builder.HasKey(value => value.LocalEditionId).HasName("pk_edition_promotions");
        builder.Property(value => value.LocalEditionId).HasColumnName("local_edition_id").ValueGeneratedNever();
        builder.Property(value => value.LocalScopeKey).HasColumnName("local_scope_key");
        builder.Property(value => value.SharedEditionId).HasColumnName("shared_edition_id");
        builder.Property(value => value.SharedScopeKey).HasColumnName("shared_scope_key");
        builder.Property(value => value.LocalWorkId).HasColumnName("local_work_id");
        builder.Property(value => value.SharedWorkId).HasColumnName("shared_work_id");
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.HasOne<Edition>().WithMany()
            .HasForeignKey(value => new { value.LocalEditionId, value.LocalScopeKey, value.LocalWorkId })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey, value.WorkId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_edition_promotions_editions_local_scope");
        builder.HasOne<Edition>().WithMany()
            .HasForeignKey(value => new { value.SharedEditionId, value.SharedScopeKey, value.SharedWorkId })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey, value.WorkId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_edition_promotions_editions_shared_scope");
        builder.HasOne<CatalogWorkPromotion>().WithMany()
            .HasForeignKey(value => new { value.LocalWorkId, value.SharedWorkId })
            .HasPrincipalKey(value => new { value.LocalWorkId, value.SharedWorkId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_edition_promotions_work_promotion");
        builder.HasIndex(value => value.SharedEditionId).IsUnique()
            .HasDatabaseName("ux_edition_promotions_shared_edition");
        builder.HasIndex(value => new { value.LocalEditionId, value.LocalScopeKey, value.LocalWorkId })
            .HasDatabaseName("ix_edition_promotions_local_scope");
        builder.HasIndex(value => new { value.SharedEditionId, value.SharedScopeKey, value.SharedWorkId })
            .HasDatabaseName("ix_edition_promotions_shared_scope");
        builder.HasIndex(value => new { value.LocalWorkId, value.SharedWorkId })
            .HasDatabaseName("ix_edition_promotions_work_promotion");
    }
}
