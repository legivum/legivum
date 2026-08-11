namespace Legivum.Modules.Catalog.Contracts;

public readonly record struct CatalogEditionId(Guid Value);
public readonly record struct CatalogWorkId(Guid Value);

public enum CatalogFormat
{
    Print = 1,
    EBook = 2,
    Audiobook = 3
}

public sealed record AddBookDraftRequest(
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
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    CatalogFormat Format,
    Guid TargetLibraryId);

public sealed record BookDraftProjection(
    CatalogEditionId EditionId,
    CatalogWorkId WorkId,
    string Title,
    CatalogFormat Format);

public interface ICatalogDraftWriter
{
    Task<BookDraftProjection> WriteDraftAsync(
        AddBookDraftRequest request,
        CancellationToken cancellationToken);
}
