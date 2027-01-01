using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class BookCategoryConfiguration : IEntityTypeConfiguration<BookCategory>
{
    internal const string SearchName = "SearchName";

    public void Configure(EntityTypeBuilder<BookCategory> builder)
    {
        builder.ToTable("categories", "libraries", table =>
        {
            table.HasCheckConstraint(
                "ck_categories_name",
                "char_length(name) BETWEEN 1 AND 80 AND name = btrim(name) AND name !~ '[[:cntrl:]]'");
            table.HasCheckConstraint("ck_categories_subject", "subject IS NULL OR subject ~ '^[a-z]+(-[a-z]+)*$'");
            table.HasCheckConstraint("ck_categories_parent", "parent_id <> id");
            table.HasCheckConstraint("ck_categories_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_categories");
        builder.HasAlternateKey(value => new { value.Id, value.LibraryId })
            .HasName("ak_categories_id_library_id");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.LibraryId).HasColumnName("library_id");
        builder.Property(value => value.Name).HasColumnName("name").HasMaxLength(BookCategory.MaximumNameLength);
        builder.Property(value => value.Subject).HasColumnName("subject").HasMaxLength(CommonSubjects.MaximumCodeLength);
        builder.Property<string>(SearchName).HasColumnName("search_name")
            .HasMaxLength(BookCategory.MaximumNameLength)
            .HasComputedColumnSql(SearchKey.Sql("name"), stored: true);
        builder.Property(value => value.ParentId).HasColumnName("parent_id");
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasOne<Library>().WithMany()
            .HasForeignKey(value => value.LibraryId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_categories_libraries_library_id");
        // Both belong to the same library. Checked at the end of a statement, so
        // that a library can go with all its categories at once.
        builder.HasOne<BookCategory>().WithMany()
            .HasForeignKey(value => new { value.ParentId, value.LibraryId })
            .HasPrincipalKey(value => new { value.Id, value.LibraryId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("fk_categories_categories_parent_library");
        builder.HasIndex(value => new { value.ParentId, value.LibraryId })
            .HasDatabaseName("ix_categories_parent_library");
        builder.HasIndex(nameof(BookCategory.LibraryId), SearchName)
            .IsUnique()
            .HasDatabaseName("ux_categories_library_search_name");
    }
}

internal sealed class BookCategoryAssignmentConfiguration : IEntityTypeConfiguration<BookCategoryAssignment>
{
    public void Configure(EntityTypeBuilder<BookCategoryAssignment> builder)
    {
        builder.ToTable("book_categories", "libraries");
        builder.HasKey(value => new { value.CatalogEntryId, value.CategoryId }).HasName("pk_book_categories");
        builder.Property(value => value.CatalogEntryId).HasColumnName("catalog_entry_id");
        builder.Property(value => value.CategoryId).HasColumnName("category_id");
        builder.Property(value => value.LibraryId).HasColumnName("library_id");
        // Both the book and the category belong to the same library.
        builder.HasOne<BookCategory>().WithMany()
            .HasForeignKey(value => new { value.CategoryId, value.LibraryId })
            .HasPrincipalKey(value => new { value.Id, value.LibraryId })
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_book_categories_categories_category_library");
        builder.HasIndex(value => new { value.CategoryId, value.LibraryId })
            .HasDatabaseName("ix_book_categories_category_library");
        builder.HasIndex(value => new { value.CatalogEntryId, value.LibraryId })
            .HasDatabaseName("ix_book_categories_entry_library");
    }
}
