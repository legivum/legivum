namespace Legivum.Modules.Libraries.Contracts;

public sealed record BookSearchItemResponse(
    Guid CopyId,
    Guid CatalogEntryId,
    Guid EditionId,
    Guid WorkId,
    string Title,
    string? Subtitle,
    string? Isbn,
    string Format,
    string Medium,
    string CopyState,
    bool HideFromPublic,
    Guid LibraryId,
    string LibraryName,
    Guid? LocationId,
    string? LocationName,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    Guid? ReadingId,
    string? ReadingStatus,
    bool HasCompleted,
    DateTimeOffset CreatedAt,
    string? CoverDesign = null);

public sealed record BookSearchResponse(
    IReadOnlyList<BookSearchItemResponse> Items,
    string? NextCursor,
    // Matching copies in all; present on the first page only.
    int? TotalCount = null);
