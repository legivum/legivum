namespace Legivum.Modules.Catalog.Contracts;

/// <summary>What <see cref="CatalogBookProjection"/> leaves out of an edition.</summary>
public sealed record CatalogEditionFacts(
    string? OriginalTitle,
    string? Language,
    string? Publisher,
    string? PublicationPlace,
    int? EditionNumber,
    string? EditionStatement,
    CatalogSeriesAndSize SeriesAndSize);

public interface ICatalogEditionFactsReader
{
    /// <summary>Keyed by catalog entry. The caller has already proved access.</summary>
    Task<IReadOnlyDictionary<Guid, CatalogEditionFacts>> ReadAsync(
        CatalogProjectionQuery query,
        CancellationToken cancellationToken);
}
