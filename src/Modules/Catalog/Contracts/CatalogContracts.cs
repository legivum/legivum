using System.Collections.Immutable;

namespace Legivum.Modules.Catalog.Contracts;

public readonly record struct CatalogLibraryEditionId(Guid Value);
public readonly record struct CatalogEditionId(Guid Value);
public readonly record struct CatalogWorkId(Guid Value);

public enum CatalogEditionFormat
{
    Print = 1,
    EBook = 2,
    Audiobook = 3,
}

public sealed record ManualCatalogDraft(
    Guid LibraryId,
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
    ImmutableArray<string> Authors,
    ImmutableArray<string> Translators,
    CatalogEditionFormat Format);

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
    ImmutableArray<string> Authors,
    ImmutableArray<string> Translators);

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

public interface ICatalogBookProjectionReader
{
    Task<IReadOnlyList<CatalogBookProjection>> ReadAsync(
        CatalogProjectionQuery query,
        CancellationToken cancellationToken);
}
