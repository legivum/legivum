using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;

namespace Legivum.Modules.Intake.Features;

internal sealed class IsbnIntakeLookupService(
    ISharedCatalogEditionSearchReader localCatalog,
    IIsbnMetadataProvider provider)
{
    internal async Task<IsbnIntakeLookupResponse> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        var query = SharedCatalogEditionSearchQuery.Create(canonicalIsbn, limit: 1);
        IReadOnlyList<SharedCatalogEditionSearchItem> localMatches =
            await localCatalog.SearchAsync(query, cancellationToken);
        SharedCatalogEditionSearchItem? exactLocalMatch = localMatches.FirstOrDefault(
            item => CatalogIsbnValidator.TryCanonicalize(item.Isbn, out string itemIsbn) &&
                string.Equals(itemIsbn, canonicalIsbn, StringComparison.Ordinal));
        if (exactLocalMatch is not null)
        {
            return new IsbnIntakeLookupResponse(
                "Found",
                FromLocalCatalog(exactLocalMatch, canonicalIsbn));
        }

        IsbnMetadataProviderResult external = await provider.LookupAsync(
            canonicalIsbn,
            cancellationToken);
        return external.Status switch
        {
            IsbnMetadataProviderStatus.Found when
                external.Candidate is not null &&
                CatalogIsbnValidator.TryCanonicalize(
                    external.Candidate.Isbn,
                    out string providerIsbn) &&
                string.Equals(providerIsbn, canonicalIsbn, StringComparison.Ordinal) =>
                new IsbnIntakeLookupResponse("Found", FromProvider(external.Candidate)),
            IsbnMetadataProviderStatus.NotFound =>
                new IsbnIntakeLookupResponse("NotFound", null),
            _ => new IsbnIntakeLookupResponse("Unavailable", null),
        };
    }

    private static IsbnIntakeCandidate FromLocalCatalog(
        SharedCatalogEditionSearchItem item,
        string canonicalIsbn)
    {
        var sources = new List<IntakeFieldSource>();
        AddSource(sources, "isbn", "LocalCatalog", null);
        AddSource(sources, "title", "LocalCatalog", null);
        AddWhenPresent(sources, "subtitle", item.Subtitle, "LocalCatalog", null);
        AddWhenPresent(sources, "authors", item.Authors.Length, "LocalCatalog", null);
        AddWhenPresent(sources, "translators", item.Translators.Length, "LocalCatalog", null);
        AddSource(sources, "format", "LocalCatalog", null);

        return new IsbnIntakeCandidate(
            item.Isbn ?? canonicalIsbn,
            item.Title,
            item.Subtitle,
            null,
            null,
            null,
            null,
            null,
            null,
            item.Authors,
            item.Translators,
            item.Format,
            item.SharedEditionId,
            "LocalCatalog",
            sources);
    }

    private static IsbnIntakeCandidate FromProvider(IsbnMetadataProviderCandidate item)
    {
        var sources = new List<IntakeFieldSource>();
        AddSource(sources, "isbn", item.Provider, item.SourceUrl);
        AddSource(sources, "title", item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "subtitle", item.Subtitle, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "titleLanguage", item.Language, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "editionLanguage", item.Language, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "publisher", item.Publisher, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "publicationPlace", item.PublicationPlace, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "publicationYear", item.PublicationYear, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "pageCount", item.PageCount, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "seriesTitle", item.SeriesTitle, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "seriesNumber", item.SeriesNumber, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "heightMillimetres", item.HeightMillimetres, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "authors", item.Authors.Count, item.Provider, item.SourceUrl);
        AddWhenPresent(sources, "translators", item.Translators.Count, item.Provider, item.SourceUrl);
        AddSource(sources, "format", item.Provider, item.SourceUrl);

        return new IsbnIntakeCandidate(
            item.Isbn,
            item.Title,
            item.Subtitle,
            item.Language,
            item.Language,
            item.Publisher,
            item.PublicationPlace,
            item.PublicationYear,
            item.PageCount,
            item.Authors,
            item.Translators,
            "Print",
            null,
            item.Provider,
            sources,
            item.SeriesTitle,
            item.SeriesNumber,
            item.HeightMillimetres);
    }

    private static void AddWhenPresent(
        ICollection<IntakeFieldSource> sources,
        string field,
        object? value,
        string provider,
        string? sourceUrl)
    {
        if (value is not null && value is not 0)
        {
            AddSource(sources, field, provider, sourceUrl);
        }
    }

    private static void AddSource(
        ICollection<IntakeFieldSource> sources,
        string field,
        string provider,
        string? sourceUrl) =>
        sources.Add(new IntakeFieldSource(field, provider, sourceUrl));
}
