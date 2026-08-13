namespace Legivum.Modules.Libraries.Contracts;

public sealed record AddBookRequest(
    string Title,
    string? TitleLanguage,
    string? OriginalTitle,
    string? OriginalTitleLanguage,
    string? Subtitle,
    string? EditionLanguage,
    string? Publisher,
    int? PublicationYear,
    int? EditionNumber,
    string? EditionStatement,
    string? Isbn,
    int? PageCount,
    int? DurationSeconds,
    IReadOnlyList<string>? Authors,
    IReadOnlyList<string>? Translators,
    string Format,
    string CopyMedium);

public sealed record BookCopyResponse(
    Guid Id,
    Guid LibraryId,
    Guid CatalogEntryId,
    string Format,
    string Medium,
    string State,
    DateTimeOffset CreatedAt);

public sealed record BookListItemResponse(
    Guid Id,
    Guid CatalogEntryId,
    string Title,
    string? Subtitle,
    string? Isbn,
    string Format,
    string Medium,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    DateTimeOffset CreatedAt);

public sealed record BookListResponse(
    IReadOnlyList<BookListItemResponse> Items,
    string? NextCursor);
