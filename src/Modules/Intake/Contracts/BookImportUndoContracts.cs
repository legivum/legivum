namespace Legivum.Modules.Intake.Contracts;

// Imports of the signed-in account into one library, the newest first.
public sealed record BookImportListResponse(IReadOnlyList<BookImportResponse> Items);

public sealed record BookImportResponse(
    Guid Id,
    string Source,
    DateTimeOffset CreatedAt,
    // The books of the list that something was added for.
    int BookCount,
    DateTimeOffset? UndoneAt,
    // How many of them stayed when it was undone.
    int? KeptCount);

public sealed record BookImportUndoPreviewResponse(
    BookImportResponse Import,
    BookImportRemovalResponse Removes,
    // Books that were changed or used since. Each stays with everything the
    // import added to it.
    int KeptCount,
    // The first hundred of them.
    IReadOnlyList<KeptImportedBookResponse> Kept,
    // Stands for exactly what Removes counts.
    string ConfirmationToken);

public sealed record BookImportRemovalResponse(
    int Books,
    int Readings,
    int Ratings,
    int Notes,
    int ToRead,
    int Categories,
    // Books that go back to the list of books to read, which they had left only
    // because the import said they are finished.
    int ReturnsToList);

public sealed record KeptImportedBookResponse(
    string Title,
    // Details, Copy, Cover, Categories, Reading, ToRead, or InUse when something
    // outside the account or the library refers to it.
    string Reason);

public sealed record UndoBookImportRequest(string ConfirmationToken);
