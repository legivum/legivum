namespace Legivum.Modules.Libraries.Domain;

/// <summary>
/// A name the members of a library sort its books by, such as "Philosophy" or
/// "Mother's books". Names that differ only in case or accents are one category.
/// </summary>
internal sealed class BookCategory
{
    internal const int MaximumNameLength = 80;
    internal const int MaximumPerLibrary = 200;
    internal const int MaximumPerBook = 10;

    private BookCategory()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid LibraryId { get; private set; }
    internal string Name { get; private set; } = string.Empty;
    // One of the CommonSubjects, or null for a name that means something only here.
    internal string? Subject { get; private set; }
    // The category it lies under, or null at the top. CategoryTree has the rules.
    internal Guid? ParentId { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static BookCategory Create(Guid libraryId, string name, DateTimeOffset now, Guid? id = null)
    {
        if (libraryId == Guid.Empty || id == Guid.Empty || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Category identity is invalid.");
        }
        return new BookCategory
        {
            Id = id ?? Guid.CreateVersion7(),
            LibraryId = libraryId,
            Name = Canonicalize(name),
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal void Change(string name, string? subject, DateTimeOffset now)
    {
        if (subject is not null && !CommonSubjects.IsKnown(subject))
        {
            throw new ArgumentException("The common subject is unknown.", nameof(subject));
        }
        Name = Canonicalize(name);
        Subject = subject;
        UpdatedAt = now > UpdatedAt ? now : UpdatedAt;
    }

    internal void PutUnder(Guid? parentId, DateTimeOffset now)
    {
        if (parentId == Id || parentId == Guid.Empty)
        {
            throw new ArgumentException("The parent category is invalid.", nameof(parentId));
        }
        if (ParentId == parentId)
        {
            return;
        }
        ParentId = parentId;
        UpdatedAt = now > UpdatedAt ? now : UpdatedAt;
    }

    internal static string Canonicalize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string canonical = name.Normalize().Trim();
        if (canonical.Any(char.IsControl) ||
            !UnicodeScalarLength.IsBetween(canonical, 1, MaximumNameLength))
        {
            throw new ArgumentException("Category name is invalid.", nameof(name));
        }
        return canonical;
    }
}

/// <summary>One book of a library in one of its categories.</summary>
internal sealed class BookCategoryAssignment
{
    private BookCategoryAssignment()
    {
    }

    internal Guid CatalogEntryId { get; private set; }
    internal Guid CategoryId { get; private set; }
    internal Guid LibraryId { get; private set; }

    internal static BookCategoryAssignment Create(BookCategory category, Guid catalogEntryId) =>
        catalogEntryId == Guid.Empty
            ? throw new ArgumentException("The categorized book is invalid.", nameof(catalogEntryId))
            : new BookCategoryAssignment
            {
                CatalogEntryId = catalogEntryId,
                CategoryId = category.Id,
                LibraryId = category.LibraryId,
            };
}
