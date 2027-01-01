using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Intake.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class IntakeModelConfiguration : ILegivumModelConfiguration
{
    public int Order => 800;

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new BookImportConfiguration());
        modelBuilder.ApplyConfiguration(new BookImportRowConfiguration());
    }
}

// Libraries, accounts, books and readings belong to other modules, so their IDs
// are kept without a foreign key.
internal sealed class BookImportConfiguration : IEntityTypeConfiguration<BookImport>
{
    public void Configure(EntityTypeBuilder<BookImport> builder)
    {
        builder.ToTable("imports", "intake", table =>
        {
            table.HasCheckConstraint(
                "ck_imports_identity",
                "id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "library_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "account_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_imports_source", "source ~ '^[a-z-]{1,40}$'");
            table.HasCheckConstraint("ck_imports_book_count", "book_count >= 1");
            table.HasCheckConstraint(
                "ck_imports_undone",
                "(undone_at IS NULL AND kept_count IS NULL) OR " +
                "(undone_at >= created_at AND kept_count IS NOT NULL AND kept_count BETWEEN 0 AND book_count)");
        });
        builder.HasKey(value => value.Id).HasName("pk_imports");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.LibraryId).HasColumnName("library_id");
        builder.Property(value => value.AccountId).HasColumnName("account_id");
        builder.Property(value => value.Source).HasColumnName("source")
            .HasMaxLength(BookImport.MaximumSourceLength);
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.BookCount).HasColumnName("book_count");
        builder.Property(value => value.UndoneAt).HasColumnName("undone_at");
        builder.Property(value => value.KeptCount).HasColumnName("kept_count");
        builder.HasMany(value => value.Rows).WithOne()
            .HasForeignKey(value => value.ImportId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_import_rows_imports_import_id");
        builder.HasIndex(value => new { value.AccountId, value.LibraryId, value.CreatedAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("ix_imports_account_library_created_desc");
    }
}

internal sealed class BookImportRowConfiguration : IEntityTypeConfiguration<BookImportRow>
{
    public void Configure(EntityTypeBuilder<BookImportRow> builder)
    {
        builder.ToTable("import_rows", "intake", table =>
        {
            table.HasCheckConstraint("ck_import_rows_title", "char_length(title) BETWEEN 1 AND 500");
            table.HasCheckConstraint(
                "ck_import_rows_book",
                "(copy_id IS NULL AND edition_id IS NULL AND catalog_entry_id IS NULL AND " +
                "cardinality(category_ids) = 0 AND cardinality(new_category_ids) = 0) OR " +
                "(copy_id IS NOT NULL AND edition_id IS NOT NULL AND catalog_entry_id IS NOT NULL AND " +
                "work_id IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_import_rows_reading",
                "work_id IS NOT NULL OR " +
                "(reading_id IS NULL AND rating_id IS NULL AND cardinality(note_ids) = 0)");
            table.HasCheckConstraint(
                "ck_import_rows_adds",
                "copy_id IS NOT NULL OR reading_id IS NOT NULL OR rating_id IS NOT NULL OR " +
                "cardinality(note_ids) > 0 OR list_entry_id IS NOT NULL");
        });
        builder.HasKey(value => value.Id).HasName("pk_import_rows");
        builder.Ignore(value => value.AddsSomething);
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.ImportId).HasColumnName("import_id");
        builder.Property(value => value.Title).HasColumnName("title").HasMaxLength(500);
        builder.Property(value => value.WorkId).HasColumnName("work_id");
        builder.Property(value => value.EditionId).HasColumnName("edition_id");
        builder.Property(value => value.CatalogEntryId).HasColumnName("catalog_entry_id");
        builder.Property(value => value.CopyId).HasColumnName("copy_id");
        builder.Property(value => value.CategoryIds).HasColumnName("category_ids").HasColumnType("uuid[]");
        builder.Property(value => value.NewCategoryIds).HasColumnName("new_category_ids").HasColumnType("uuid[]");
        builder.Property(value => value.ReadingId).HasColumnName("reading_id");
        builder.Property(value => value.RatingId).HasColumnName("rating_id");
        builder.Property(value => value.NoteIds).HasColumnName("note_ids").HasColumnType("uuid[]");
        builder.Property(value => value.ListEntryId).HasColumnName("list_entry_id");
        builder.HasIndex(value => value.ImportId).HasDatabaseName("ix_import_rows_import_id");
    }
}
