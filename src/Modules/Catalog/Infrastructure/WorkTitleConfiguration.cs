using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class WorkTitleConfiguration : IEntityTypeConfiguration<WorkTitle>
{
    public void Configure(EntityTypeBuilder<WorkTitle> builder)
    {
        builder.ToTable("work_titles", "catalog", table =>
        {
            table.HasCheckConstraint("ck_work_titles_kind", "kind IN ('Preferred', 'Original', 'Alternative')");
            table.HasCheckConstraint("ck_work_titles_value", "char_length(value) BETWEEN 1 AND 500 AND value !~ E'[\\r\\n]'");
            table.HasCheckConstraint("ck_work_titles_language", CatalogConfigurationRules.Language("language"));
            table.HasCheckConstraint("ck_work_titles_position", "position BETWEEN 0 AND 15");
        });
        builder.HasKey(value => value.Id).HasName("pk_work_titles");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.WorkId).HasColumnName("work_id");
        builder.Property(value => value.ScopeKey).HasColumnName("scope_key");
        builder.Property(value => value.Kind).HasColumnName("kind").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.Value).HasColumnName("value").HasMaxLength(500);
        builder.Property<string>("SearchValue")
            .HasColumnName("search_value")
            .HasMaxLength(500)
            .HasComputedColumnSql(SearchKey.Sql("value"), stored: true);
        builder.Property(value => value.Language).HasColumnName("language").HasMaxLength(35);
        builder.Property(value => value.Position).HasColumnName("position");
        builder.HasOne<Work>().WithMany(value => value.Titles)
            .HasForeignKey(value => new { value.WorkId, value.ScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_work_titles_works_work_scope");
        builder.HasIndex(value => new { value.WorkId, value.Kind, value.Position })
            .IsUnique().HasDatabaseName("ux_work_titles_work_kind_position");
        builder.HasIndex(value => new { value.WorkId, value.ScopeKey })
            .HasDatabaseName("ix_work_titles_work_scope");
        builder.HasIndex(value => value.WorkId).IsUnique()
            .HasFilter("kind = 'Original'").HasDatabaseName("ux_work_titles_original");
        builder.HasIndex(value => new { value.WorkId, value.Language }).IsUnique()
            .AreNullsDistinct(false).HasFilter("kind = 'Preferred'")
            .HasDatabaseName("ux_work_titles_preferred_language");
        builder.HasIndex("SearchValue")
            .HasDatabaseName("ix_work_titles_search_value_trgm")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");
    }
}
