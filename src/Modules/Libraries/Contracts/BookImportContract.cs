namespace Legivum.Modules.Libraries.Contracts;

public enum BookImportAccess
{
    Allowed,
    NotFound,
    Forbidden,
}

public enum BookImportMatchKind
{
    // This entry of the list was brought in before, into any library the
    // account can open.
    Imported,
    SameIsbn,
    // The same title, and no author who speaks against it. Not proof.
    SameTitle,
}

// The key names the entry in the list it comes from, such as "goodreads:42".
public sealed record BookImportQuery(string Key, AddBookRequest Book);

public sealed record BookImportMatch(
    BookImportMatchKind Kind,
    Guid LibraryId,
    string LibraryName,
    Guid CopyId,
    Guid CatalogEntryId,
    string Title,
    IReadOnlyList<string> Authors,
    string? Isbn);

public sealed record ImportedBook(
    Guid WorkId,
    Guid EditionId,
    Guid CopyId,
    Guid CatalogEntryId,
    string Title,
    IReadOnlyList<Guid> CategoryIds,
    // Those of them that the library did not have.
    IReadOnlyList<Guid> NewCategoryIds);

public sealed class TooManyCategoriesException()
    : InvalidOperationException("A book has at most 10 categories and a library 200.");

/// <summary>
/// Brings books of a list into a library. The caller owns the transaction and
/// SaveChanges, so a book and what else the list says about it arrive together.
/// </summary>
public interface ILibraryBookImporter
{
    // Importing asks for the same role as adding a book.
    Task<BookImportAccess> AuthorizeAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken);

    bool IsValid(Guid libraryId, AddBookRequest book, IReadOnlyCollection<string> categories);

    // Imports into one library run one after another, so that two of them do
    // not both find a book missing.
    Task LockAsync(Guid libraryId, CancellationToken cancellationToken);

    // By key: the book of the library that is most likely the same one.
    Task<IReadOnlyDictionary<string, BookImportMatch>> MatchAsync(
        Guid accountId,
        Guid libraryId,
        IReadOnlyCollection<BookImportQuery> queries,
        CancellationToken cancellationToken);

    Task<ImportedBook> StageAsync(
        Guid accountId,
        Guid libraryId,
        BookImportQuery book,
        bool archived,
        IReadOnlyList<string> categories,
        CancellationToken cancellationToken);
}
