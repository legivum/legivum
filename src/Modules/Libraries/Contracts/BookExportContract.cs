namespace Legivum.Modules.Libraries.Contracts;

// One copy with everything the library knows about it, for a file of the
// library's own books.
public sealed record ExportedBookResponse(
    Guid CopyId,
    Guid WorkId,
    string Title,
    string? Subtitle,
    string? OriginalTitle,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    string? Publisher,
    string? PublicationPlace,
    int? PublicationYear,
    int? EditionNumber,
    string? EditionStatement,
    string? SeriesTitle,
    string? SeriesNumber,
    string? Isbn,
    string? Language,
    int? PageCount,
    int? DurationSeconds,
    int? HeightMillimetres,
    string Format,
    string Medium,
    string? Binding,
    string? Condition,
    // From the outermost place to the shelf.
    IReadOnlyList<string> Location,
    IReadOnlyList<string> Categories,
    DateOnly? AcquiredOn,
    string? AcquisitionSource,
    string? Note,
    string State,
    DateTimeOffset CreatedAt);

public sealed record BookExportResponse(
    IReadOnlyList<ExportedBookResponse> Items,
    string? NextCursor);
