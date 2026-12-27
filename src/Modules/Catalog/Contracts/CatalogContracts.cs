using System.Collections.Immutable;

namespace Legivum.Modules.Catalog.Contracts;

public readonly record struct CatalogLibraryEditionId(Guid Value);
public readonly record struct CatalogEditionId(Guid Value);
public readonly record struct CatalogWorkId(Guid Value);

public sealed record CatalogPromotionRequest(
    Guid SourceLibraryId,
    CatalogLibraryEditionId SourceCatalogEntryId);

public enum CatalogPromotionStatus
{
    Promoted = 1,
    AlreadyPromoted = 2,
    SourceNotFound = 3,
    SourceNotLocal = 4,
}

public sealed record CatalogPromotionResult(
    CatalogPromotionStatus Status,
    CatalogEditionId? SharedEditionId,
    CatalogWorkId? SharedWorkId);

public sealed record SharedCatalogBindingRequest(
    Guid TargetLibraryId,
    CatalogEditionId SharedEditionId);

public sealed record SharedCatalogBindingReference(
    CatalogLibraryEditionId CatalogEntryId,
    CatalogEditionFormat Format,
    bool WasStaged);

public enum CatalogEditionFormat
{
    Print = 1,
    EBook = 2,
    Audiobook = 3,
}

public enum CatalogRecordScope
{
    Shared = 1,
    Library = 2,
}

public sealed class ManualCatalogDraft
{
    private ManualCatalogDraft(
        Guid libraryId,
        string title,
        string? titleLanguage,
        string? originalTitle,
        string? originalTitleLanguage,
        string? subtitle,
        string? editionLanguage,
        string? publisher,
        string? publicationPlace,
        int? publicationYear,
        int? editionNumber,
        string? editionStatement,
        string? isbn,
        int? pageCount,
        int? durationSeconds,
        ImmutableArray<string> authors,
        ImmutableArray<string> translators,
        CatalogEditionFormat format,
        CatalogSeriesAndSize seriesAndSize)
    {
        LibraryId = libraryId;
        Title = title;
        TitleLanguage = titleLanguage;
        OriginalTitle = originalTitle;
        OriginalTitleLanguage = originalTitleLanguage;
        Subtitle = subtitle;
        EditionLanguage = editionLanguage;
        Publisher = publisher;
        PublicationPlace = publicationPlace;
        PublicationYear = publicationYear;
        EditionNumber = editionNumber;
        EditionStatement = editionStatement;
        Isbn = isbn;
        PageCount = pageCount;
        DurationSeconds = durationSeconds;
        Authors = authors;
        Translators = translators;
        Format = format;
        SeriesAndSize = seriesAndSize;
    }

    public Guid LibraryId { get; }
    public string Title { get; }
    public string? TitleLanguage { get; }
    public string? OriginalTitle { get; }
    public string? OriginalTitleLanguage { get; }
    public string? Subtitle { get; }
    public string? EditionLanguage { get; }
    public string? Publisher { get; }
    public string? PublicationPlace { get; }
    public int? PublicationYear { get; }
    public int? EditionNumber { get; }
    public string? EditionStatement { get; }
    public string? Isbn { get; }
    public int? PageCount { get; }
    public int? DurationSeconds { get; }
    public ImmutableArray<string> Authors { get; }
    public ImmutableArray<string> Translators { get; }
    public CatalogEditionFormat Format { get; }
    public CatalogSeriesAndSize SeriesAndSize { get; }

    public static ManualCatalogDraft Create(
        Guid libraryId,
        string title,
        string? titleLanguage,
        string? originalTitle,
        string? originalTitleLanguage,
        string? subtitle,
        string? editionLanguage,
        string? publisher,
        string? publicationPlace,
        int? publicationYear,
        int? editionNumber,
        string? editionStatement,
        string? isbn,
        int? pageCount,
        int? durationSeconds,
        IEnumerable<string>? authors,
        IEnumerable<string>? translators,
        CatalogEditionFormat format,
        CatalogSeriesAndSize? seriesAndSize = null)
    {
        if (libraryId == Guid.Empty)
        {
            throw new ArgumentException(
                "Catalog owner library is invalid.",
                nameof(libraryId));
        }
        CatalogEditionRules.Validate(
            format,
            pageCount,
            durationSeconds,
            publicationYear,
            editionNumber);

        string canonicalTitle = CatalogText.RequiredSingleLine(
            title,
            500,
            nameof(title));
        string? canonicalOriginalTitle = CatalogText.OptionalSingleLine(
            originalTitle,
            500,
            nameof(originalTitle));
        string? canonicalOriginalTitleLanguage = CatalogLanguage.Canonicalize(
            originalTitleLanguage,
            nameof(originalTitleLanguage));
        if (canonicalOriginalTitle is null && canonicalOriginalTitleLanguage is not null)
        {
            throw new ArgumentException(
                "Original title language requires an original title.",
                nameof(originalTitleLanguage));
        }

        return new ManualCatalogDraft(
            libraryId,
            canonicalTitle,
            CatalogLanguage.Canonicalize(titleLanguage, nameof(titleLanguage)),
            canonicalOriginalTitle,
            canonicalOriginalTitleLanguage,
            CatalogText.OptionalSingleLine(subtitle, 500, nameof(subtitle)),
            CatalogLanguage.Canonicalize(editionLanguage, nameof(editionLanguage)),
            CatalogText.OptionalSingleLine(publisher, 300, nameof(publisher)),
            CatalogText.OptionalSingleLine(publicationPlace, 200, nameof(publicationPlace)),
            publicationYear,
            editionNumber,
            CatalogText.OptionalSingleLine(
                editionStatement,
                120,
                nameof(editionStatement)),
            CatalogIsbn.CanonicalizeOptional(isbn),
            pageCount,
            durationSeconds,
            CanonicalizeContributors(authors, nameof(authors)),
            CanonicalizeContributors(translators, nameof(translators)),
            format,
            seriesAndSize ?? CatalogSeriesAndSize.None);
    }

    private static ImmutableArray<string> CanonicalizeContributors(
        IEnumerable<string>? values,
        string parameterName)
    {
        if (values is null)
        {
            return [];
        }

        var result = ImmutableArray.CreateBuilder<string>();
        foreach (string value in values)
        {
            if (result.Count == 16)
            {
                throw new ArgumentException(
                    "Catalog contributor collection is invalid.",
                    parameterName);
            }
            result.Add(CatalogText.RequiredSingleLine(value, 300, parameterName));
        }
        return result.ToImmutable();
    }
}

public sealed record CatalogDraftReference(
    CatalogLibraryEditionId CatalogEntryId,
    CatalogEditionId EditionId,
    CatalogWorkId WorkId);

public sealed record CatalogBookProjection(
    CatalogLibraryEditionId CatalogEntryId,
    CatalogEditionId EditionId,
    CatalogWorkId WorkId,
    string PrintedTitle,
    string? Subtitle,
    string? Isbn,
    CatalogEditionFormat Format,
    CatalogRecordScope Scope,
    CatalogEditionId? SharedEditionId,
    ImmutableArray<string> Authors,
    ImmutableArray<string> Translators,
    int? PageCount = null,
    int? DurationSeconds = null,
    int? PublicationYear = null,
    int? HeightMillimetres = null);

public sealed record CatalogProjectionQuery
{
    public const int MaximumEntryCount = 50;

    public CatalogProjectionQuery(IReadOnlyCollection<CatalogLibraryEditionId> catalogEntryIds)
    {
        ArgumentNullException.ThrowIfNull(catalogEntryIds);
        if (catalogEntryIds.Count is < 1 or > MaximumEntryCount ||
            catalogEntryIds.Any(entryId => entryId.Value == Guid.Empty) ||
            catalogEntryIds.Distinct().Count() != catalogEntryIds.Count)
        {
            throw new ArgumentException("Catalog projection entries are invalid.", nameof(catalogEntryIds));
        }

        CatalogEntryIds = [.. catalogEntryIds];
    }

    public ImmutableArray<CatalogLibraryEditionId> CatalogEntryIds { get; }
}

public interface ICatalogDraftWriter
{
    CatalogDraftReference StageManualDraft(ManualCatalogDraft draft);
}

public interface ICatalogPromotionService
{
    Task<CatalogPromotionResult> PromoteAsync(
        CatalogPromotionRequest request,
        CancellationToken cancellationToken);
}

public interface ISharedCatalogBindingWriter
{
    Task<SharedCatalogBindingReference?> StageAsync(
        SharedCatalogBindingRequest request,
        CancellationToken cancellationToken);
}

public interface ICatalogBookProjectionReader
{
    Task<IReadOnlyList<CatalogBookProjection>> ReadAsync(
        CatalogProjectionQuery query,
        CancellationToken cancellationToken);
}

public sealed record CatalogLocalMetadataQuery(
    Guid LibraryId,
    CatalogLibraryEditionId CatalogEntryId);

public sealed record CatalogLocalMetadata(
    CatalogLibraryEditionId CatalogEntryId,
    CatalogEditionId EditionId,
    CatalogWorkId WorkId,
    long Revision,
    string Title,
    string? TitleLanguage,
    string? OriginalTitle,
    string? OriginalTitleLanguage,
    string? Subtitle,
    string? EditionLanguage,
    string? Publisher,
    string? PublicationPlace,
    int? PublicationYear,
    int? EditionNumber,
    string? EditionStatement,
    string? Isbn,
    int? PageCount,
    int? DurationSeconds,
    ImmutableArray<string> Authors,
    ImmutableArray<string> Translators,
    CatalogEditionFormat Format,
    CatalogSeriesAndSize SeriesAndSize);

public sealed record CatalogLocalMetadataUpdate(
    CatalogLibraryEditionId CatalogEntryId,
    long ExpectedRevision,
    ManualCatalogDraft Draft);

public enum CatalogLocalMetadataUpdateStatus
{
    Updated = 1,
    NotFound = 2,
    RevisionConflict = 3,
    FormatConflict = 4,
}

public sealed record CatalogLocalMetadataUpdateResult(
    CatalogLocalMetadataUpdateStatus Status,
    long? Revision,
    CatalogLocalMetadata? Metadata = null);

public interface ICatalogLocalMetadataStore
{
    Task<CatalogLocalMetadata?> ReadAsync(
        CatalogLocalMetadataQuery query,
        CancellationToken cancellationToken);

    Task<CatalogLocalMetadataUpdateResult> UpdateAsync(
        CatalogLocalMetadataUpdate update,
        CancellationToken cancellationToken);
}

public sealed record CatalogName(string Name, int BookCount);

public enum CatalogNameKind
{
    Publisher,
    Author,
}

/// <summary>
/// The publisher and author names of one library's own records. Records of the
/// shared catalog are left out, because a library cannot change them.
/// </summary>
public interface ICatalogNameStore
{
    Task<IReadOnlyList<CatalogName>> ListAsync(
        Guid libraryId,
        CatalogNameKind kind,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Gives the new name to every record with one of the names, and returns how many books changed.</summary>
    Task<int> RenameAsync(
        Guid libraryId,
        CatalogNameKind kind,
        IReadOnlyCollection<string> names,
        string newName,
        CancellationToken cancellationToken);
}
