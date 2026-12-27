using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class EditionConfiguration : IEntityTypeConfiguration<Edition>
{
    public void Configure(EntityTypeBuilder<Edition> builder)
    {
        builder.ToTable("editions", "catalog", table =>
        {
            table.HasCheckConstraint("ck_editions_scope_owner", CatalogConfigurationRules.Scope);
            table.HasCheckConstraint("ck_editions_provenance", CatalogConfigurationRules.Provenance);
            table.HasCheckConstraint("ck_editions_printed_title", "char_length(printed_title) BETWEEN 1 AND 500 AND printed_title !~ E'[\\r\\n]'");
            table.HasCheckConstraint("ck_editions_subtitle", "subtitle IS NULL OR (char_length(subtitle) BETWEEN 1 AND 500 AND subtitle !~ E'[\\r\\n]')");
            table.HasCheckConstraint("ck_editions_language", CatalogConfigurationRules.Language("language"));
            table.HasCheckConstraint("ck_editions_publisher", "publisher IS NULL OR (char_length(publisher) BETWEEN 1 AND 300 AND publisher !~ E'[\\r\\n]')");
            table.HasCheckConstraint("ck_editions_publication_year", "publication_year IS NULL OR publication_year BETWEEN 1 AND 9999");
            table.HasCheckConstraint("ck_editions_edition_number", "edition_number IS NULL OR edition_number BETWEEN 1 AND 1000000");
            table.HasCheckConstraint("ck_editions_statement", "edition_statement IS NULL OR (char_length(edition_statement) BETWEEN 1 AND 120 AND edition_statement !~ E'[\\r\\n]')");
            table.HasCheckConstraint("ck_editions_format", "format IN ('Print', 'EBook', 'Audiobook')");
            table.HasCheckConstraint("ck_editions_page_count", "page_count IS NULL OR page_count BETWEEN 1 AND 10000000");
            table.HasCheckConstraint("ck_editions_duration", "(duration_seconds IS NULL OR duration_seconds BETWEEN 1 AND 10000000) AND (format = 'Audiobook' OR duration_seconds IS NULL)");
            table.HasCheckConstraint("ck_editions_series", "(series_title IS NULL OR (char_length(series_title) BETWEEN 1 AND 300 AND series_title !~ E'[\\r\\n]')) AND (series_number IS NULL OR (series_title IS NOT NULL AND char_length(series_number) BETWEEN 1 AND 40 AND series_number !~ E'[\\r\\n]'))");
            table.HasCheckConstraint("ck_editions_height", "height_millimetres IS NULL OR height_millimetres BETWEEN 20 AND 2000");
            table.HasCheckConstraint("ck_editions_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_editions");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.WorkId).HasColumnName("work_id");
        builder.Property(value => value.Scope).HasColumnName("scope").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.OwnerLibraryId).HasColumnName("owner_library_id");
        builder.Property(value => value.ScopeKey).HasColumnName("scope_key");
        builder.Property(value => value.Provenance).HasColumnName("provenance").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.PrintedTitle).HasColumnName("printed_title").HasMaxLength(500);
        builder.Property<string>("SearchTitle")
            .HasColumnName("search_title")
            .HasMaxLength(500)
            .HasComputedColumnSql(SearchKey.Sql("printed_title"), stored: true);
        builder.Property(value => value.Subtitle).HasColumnName("subtitle").HasMaxLength(500);
        builder.Property(value => value.Language).HasColumnName("language").HasMaxLength(35);
        builder.Property(value => value.Publisher).HasColumnName("publisher").HasMaxLength(300);
        builder.Property(value => value.PublicationPlace).HasColumnName("publication_place").HasMaxLength(200);
        builder.Property(value => value.PublicationYear).HasColumnName("publication_year");
        builder.Property(value => value.EditionNumber).HasColumnName("edition_number");
        builder.Property(value => value.EditionStatement).HasColumnName("edition_statement").HasMaxLength(120);
        builder.Property(value => value.Format).HasColumnName("format").HasMaxLength(16);
        builder.Property(value => value.PageCount).HasColumnName("page_count");
        builder.Property(value => value.DurationSeconds).HasColumnName("duration_seconds");
        builder.Ignore(value => value.SeriesAndSize);
        builder.Property(value => value.SeriesTitle).HasColumnName("series_title").HasMaxLength(300);
        builder.Property(value => value.SeriesNumber).HasColumnName("series_number").HasMaxLength(40);
        builder.Property(value => value.HeightMillimetres).HasColumnName("height_millimetres");
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasAlternateKey(value => new { value.Id, value.ScopeKey }).HasName("ak_editions_id_scope_key");
        builder.HasAlternateKey(value => new { value.Id, value.ScopeKey, value.Format }).HasName("ak_editions_id_scope_key_format");
        builder.HasAlternateKey(value => new { value.Id, value.ScopeKey, value.WorkId }).HasName("ak_editions_id_scope_key_work_id");
        builder.HasOne<Work>().WithMany()
            .HasForeignKey(value => new { value.WorkId, value.ScopeKey })
            .HasPrincipalKey(value => new { value.Id, value.ScopeKey })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_editions_works_work_scope");
        builder.HasIndex(value => value.OwnerLibraryId).HasFilter("owner_library_id IS NOT NULL").HasDatabaseName("ix_editions_owner_library_id");
        builder.HasIndex(value => new { value.WorkId, value.ScopeKey })
            .HasDatabaseName("ix_editions_work_scope");
        builder.HasIndex("Scope", "SearchTitle", "Id")
            .HasDatabaseName("ix_editions_shared_search_title")
            .HasOperators("text_ops", "text_pattern_ops", "uuid_ops");
        builder.HasIndex("SearchTitle")
            .HasDatabaseName("ix_editions_search_title_trgm")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");
    }
}
