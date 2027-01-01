namespace Legivum.Modules.Libraries.Contracts;

public sealed record AddBookRequest(
    string Title,
    string Format,
    string CopyMedium,
    string? TitleLanguage = null,
    string? OriginalTitle = null,
    string? OriginalTitleLanguage = null,
    string? Subtitle = null,
    string? EditionLanguage = null,
    string? Publisher = null,
    string? PublicationPlace = null,
    int? PublicationYear = null,
    int? EditionNumber = null,
    string? EditionStatement = null,
    string? Isbn = null,
    int? PageCount = null,
    int? DurationSeconds = null,
    IReadOnlyList<string>? Authors = null,
    IReadOnlyList<string>? Translators = null,
    bool HideFromPublic = false,
    Guid? LocationId = null,
    string? Binding = null,
    string? Condition = null,
    DateOnly? AcquiredOn = null,
    string? AcquisitionSource = null,
    string? Note = null,
    string? SeriesTitle = null,
    string? SeriesNumber = null,
    int? HeightMillimetres = null,
    // When the book was added elsewhere, for one copied from a phone. A time in
    // the future counts as now.
    DateTimeOffset? AddedAt = null);

public sealed record BookCopyResponse(
    Guid Id,
    Guid LibraryId,
    Guid CatalogEntryId,
    string Format,
    string Medium,
    string State,
    bool HideFromPublic,
    DateTimeOffset CreatedAt);

public sealed record ReuseSharedBookRequest(
    Guid SharedEditionId,
    string CopyMedium,
    bool HideFromPublic = false,
    Guid? LocationId = null,
    string? Binding = null,
    string? Condition = null,
    DateOnly? AcquiredOn = null,
    string? AcquisitionSource = null,
    string? Note = null);

public sealed record CatalogPromotionResponse(
    Guid CatalogEntryId,
    Guid SharedEditionId,
    Guid SharedWorkId);

public sealed record BookListItemResponse(
    Guid Id,
    Guid CatalogEntryId,
    Guid WorkId,
    string Title,
    string? Subtitle,
    string? Isbn,
    string Format,
    string Medium,
    string Scope,
    Guid? SharedEditionId,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    string State,
    bool HideFromPublic,
    bool CanEditMetadata,
    long Revision,
    DateTimeOffset CreatedAt,
    int? PageCount,
    int? DurationSeconds,
    string? CoverDesign = null,
    int? PublicationYear = null,
    // Width over height of the photographed spine; null without a photo.
    double? SpineAspect = null,
    // Whether the front was photographed, and the revision of the book's
    // photos, so a client asks only for pictures that exist and it lacks.
    bool HasCover = false,
    long? CoverRevision = null,
    int? HeightMillimetres = null);

public sealed record BookListResponse(
    IReadOnlyList<BookListItemResponse> Items,
    string? NextCursor);

public sealed record MetadataSuggestionResponse(IReadOnlyList<string> Items);
