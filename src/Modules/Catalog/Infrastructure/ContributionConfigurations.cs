using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class WorkContributionConfiguration : IEntityTypeConfiguration<WorkContribution>
{
    public void Configure(EntityTypeBuilder<WorkContribution> builder)
    {
        builder.ToTable("work_contributions", "catalog", table => ConfigureChecks(table, "work_contributions", "Author"));
        builder.HasKey(value => new { value.WorkId, value.ContributorId, value.Role }).HasName("pk_work_contributions");
        ConfigureProperties(builder);
        builder.HasOne<Work>().WithMany()
            .HasForeignKey(value => new { value.WorkId, value.ScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_work_contributions_works_work_scope");
        builder.HasOne<Contributor>().WithMany()
            .HasForeignKey(value => new { value.ContributorId, value.ScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_work_contributions_contributors_contributor_scope");
        builder.HasIndex(value => new { value.WorkId, value.Role, value.Position }).IsUnique()
            .HasDatabaseName("ux_work_contributions_work_role_position");
        builder.HasIndex(value => new { value.WorkId, value.ScopeKey })
            .HasDatabaseName("ix_work_contributions_work_scope");
        builder.HasIndex(value => new { value.ContributorId, value.ScopeKey })
            .HasDatabaseName("ix_work_contributions_contributor_scope");
        builder.HasIndex("SearchCreditedAs")
            .HasDatabaseName("ix_work_contributions_search_credited_as_trgm")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");
    }

    private static void ConfigureProperties(EntityTypeBuilder<WorkContribution> builder)
    {
        builder.Property(value => value.WorkId).HasColumnName("work_id");
        builder.Property(value => value.ContributorId).HasColumnName("contributor_id");
        builder.Property(value => value.ScopeKey).HasColumnName("scope_key");
        builder.Property(value => value.Role).HasColumnName("role").HasMaxLength(24).HasConversion<string>();
        builder.Property(value => value.CreditedAs).HasColumnName("credited_as").HasMaxLength(300);
        builder.Property<string>("SearchCreditedAs")
            .HasColumnName("search_credited_as")
            .HasMaxLength(300)
            .HasComputedColumnSql(SearchKey.Sql("credited_as"), stored: true);
        builder.Property(value => value.Position).HasColumnName("position");
    }

    private static void ConfigureChecks(
        TableBuilder<WorkContribution> table,
        string prefix,
        string role)
    {
        table.HasCheckConstraint($"ck_{prefix}_role", $"role = '{role}'");
        table.HasCheckConstraint($"ck_{prefix}_credited_as", "char_length(credited_as) BETWEEN 1 AND 300 AND credited_as !~ E'[\\r\\n]'");
        table.HasCheckConstraint($"ck_{prefix}_position", "position BETWEEN 0 AND 15");
    }
}

internal sealed class EditionContributionConfiguration : IEntityTypeConfiguration<EditionContribution>
{
    public void Configure(EntityTypeBuilder<EditionContribution> builder)
    {
        builder.ToTable("edition_contributions", "catalog", table =>
        {
            table.HasCheckConstraint("ck_edition_contributions_role", "role = 'Translator'");
            table.HasCheckConstraint("ck_edition_contributions_credited_as", "char_length(credited_as) BETWEEN 1 AND 300 AND credited_as !~ E'[\\r\\n]'");
            table.HasCheckConstraint("ck_edition_contributions_position", "position BETWEEN 0 AND 15");
        });
        builder.HasKey(value => new { value.EditionId, value.ContributorId, value.Role }).HasName("pk_edition_contributions");
        builder.Property(value => value.EditionId).HasColumnName("edition_id");
        builder.Property(value => value.ContributorId).HasColumnName("contributor_id");
        builder.Property(value => value.ScopeKey).HasColumnName("scope_key");
        builder.Property(value => value.Role).HasColumnName("role").HasMaxLength(24).HasConversion<string>();
        builder.Property(value => value.CreditedAs).HasColumnName("credited_as").HasMaxLength(300);
        builder.Property<string>("SearchCreditedAs")
            .HasColumnName("search_credited_as")
            .HasMaxLength(300)
            .HasComputedColumnSql(SearchKey.Sql("credited_as"), stored: true);
        builder.Property(value => value.Position).HasColumnName("position");
        builder.HasOne<Edition>().WithMany()
            .HasForeignKey(value => new { value.EditionId, value.ScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_edition_contributions_editions_edition_scope");
        builder.HasOne<Contributor>().WithMany()
            .HasForeignKey(value => new { value.ContributorId, value.ScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_edition_contributions_contributors_contributor_scope");
        builder.HasIndex(value => new { value.EditionId, value.Role, value.Position }).IsUnique()
            .HasDatabaseName("ux_edition_contributions_edition_role_position");
        builder.HasIndex(value => new { value.EditionId, value.ScopeKey })
            .HasDatabaseName("ix_edition_contributions_edition_scope");
        builder.HasIndex(value => new { value.ContributorId, value.ScopeKey })
            .HasDatabaseName("ix_edition_contributions_contributor_scope");
        builder.HasIndex("SearchCreditedAs")
            .HasDatabaseName("ix_edition_contributions_search_credited_as_trgm")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");
    }
}
