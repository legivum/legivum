using Legivum.Modules.Libraries.Contracts;

namespace Legivum.Modules.Intake.Contracts;

// Rows of a book list that the client has read from a file. How the file is
// written is the client's business; the source only names where the IDs of the
// rows come from, such as "goodreads".
public sealed record ImportBooksRequest(
    string Source,
    IReadOnlyList<ImportBookRow> Rows,
    // Chosen by the client and the same for every part of one list. With it the
    // import is remembered and can be undone.
    Guid? ImportId = null);

public sealed record ImportBookRow(
    // The entry's ID in its source. It makes repeating an import harmless.
    string SourceId,
    AddBookRequest Book,
    // Shelf for a book that is here, Archive for one that was read but is not
    // here, None for a book that only goes on the list of books to read.
    string Place,
    // ToRead, Reading, Finished or Abandoned; null when the source does not say.
    string? Status = null,
    DateOnly? FinishedOn = null,
    int? FinishedYear = null,
    // A quarter star to five, in quarters.
    decimal? Stars = null,
    IReadOnlyList<string>? Notes = null,
    IReadOnlyList<string>? Categories = null,
    // The reader's answer when a book here may be the same one: its catalog
    // entry, or that it is another book. Without an answer nothing is added.
    Guid? SameAsCatalogEntryId = null,
    bool IsAnotherBook = false);

public sealed record ImportBooksResponse(IReadOnlyList<ImportRowResponse> Items);

public sealed record ImportRowResponse(
    string SourceId,
    // New: not here yet. Existing: here already; only what Adds names is
    // missing. Doubtful: needs the reader's answer. Invalid: the row cannot be
    // stored. Failed: an unexpected conflict; sending the row again is safe.
    string Status,
    // What is added, or was added: Book, ToRead, Reading, Rating, Notes.
    IReadOnlyList<string> Adds,
    ImportMatchResponse? Match = null,
    // TooManyCategories when the library cannot hold another category.
    string? Problem = null);

public sealed record ImportMatchResponse(
    Guid LibraryId,
    string LibraryName,
    Guid CopyId,
    Guid CatalogEntryId,
    string Title,
    IReadOnlyList<string> Authors,
    string? Isbn,
    // This very entry was imported before, so nothing is added to it.
    bool WasImported);
