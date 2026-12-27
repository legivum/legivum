using Legivum.Modules.Catalog.Contracts;

namespace Legivum.Modules.Catalog.Domain;

internal sealed class Edition
{
    private Edition()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid WorkId { get; private set; }
    internal CatalogScope Scope { get; private set; }
    internal Guid? OwnerLibraryId { get; private set; }
    internal Guid ScopeKey { get; private set; }
    internal CatalogProvenance Provenance { get; private set; }
    internal string PrintedTitle { get; private set; } = string.Empty;
    internal string? Subtitle { get; private set; }
    internal string? Language { get; private set; }
    internal string? Publisher { get; private set; }
    internal string? PublicationPlace { get; private set; }
    internal int? PublicationYear { get; private set; }
    internal int? EditionNumber { get; private set; }
    internal string? EditionStatement { get; private set; }
    internal string Format { get; private set; } = string.Empty;
    internal int? PageCount { get; private set; }
    internal int? DurationSeconds { get; private set; }
    internal string? SeriesTitle { get; private set; }
    internal string? SeriesNumber { get; private set; }
    internal int? HeightMillimetres { get; private set; }
    internal CatalogSeriesAndSize SeriesAndSize =>
        CatalogSeriesAndSize.Create(SeriesTitle, SeriesNumber, HeightMillimetres);
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static Edition Create(
        Guid workId,
        CatalogOwnership ownership,
        string printedTitle,
        EditionFormat format,
        int? pageCount,
        int? durationSeconds,
        DateTimeOffset now,
        string? subtitle = null,
        string? language = null,
        string? publisher = null,
        string? publicationPlace = null,
        int? publicationYear = null,
        int? editionNumber = null,
        string? editionStatement = null,
        CatalogSeriesAndSize? seriesAndSize = null)
    {
        ArgumentNullException.ThrowIfNull(ownership);
        CatalogEditionRules.Validate(
            ToContractFormat(format),
            pageCount,
            durationSeconds,
            publicationYear,
            editionNumber);
        if (workId == Guid.Empty)
        {
            throw new ArgumentException("Edition values are invalid.");
        }
        CatalogGuard.Utc(now);

        return new Edition
        {
            Id = Guid.CreateVersion7(),
            WorkId = workId,
            Scope = ownership.Scope,
            OwnerLibraryId = ownership.OwnerLibraryId,
            ScopeKey = ownership.ScopeKey,
            Provenance = CatalogProvenance.Manual,
            PrintedTitle = CatalogText.RequiredSingleLine(printedTitle, 500, nameof(printedTitle)),
            Subtitle = CatalogText.OptionalSingleLine(subtitle, 500, nameof(subtitle)),
            Language = CatalogLanguage.Canonicalize(language, nameof(language)),
            Publisher = CatalogText.OptionalSingleLine(publisher, 300, nameof(publisher)),
            PublicationPlace = CatalogText.OptionalSingleLine(publicationPlace, 200, nameof(publicationPlace)),
            PublicationYear = publicationYear,
            EditionNumber = editionNumber,
            EditionStatement = CatalogText.OptionalSingleLine(editionStatement, 120, nameof(editionStatement)),
            Format = format.ToString(),
            PageCount = pageCount,
            DurationSeconds = durationSeconds,
            SeriesTitle = seriesAndSize?.SeriesTitle,
            SeriesNumber = seriesAndSize?.SeriesNumber,
            HeightMillimetres = seriesAndSize?.HeightMillimetres,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal void UpdateMetadata(
        string printedTitle,
        string? subtitle,
        string? language,
        string? publisher,
        string? publicationPlace,
        int? publicationYear,
        int? editionNumber,
        string? editionStatement,
        int? pageCount,
        int? durationSeconds,
        CatalogSeriesAndSize seriesAndSize,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(seriesAndSize);
        CatalogEditionRules.Validate(
            ToContractFormat(Enum.Parse<EditionFormat>(Format)),
            pageCount,
            durationSeconds,
            publicationYear,
            editionNumber);
        CatalogGuard.Utc(now);

        PrintedTitle = CatalogText.RequiredSingleLine(
            printedTitle,
            500,
            nameof(printedTitle));
        Subtitle = CatalogText.OptionalSingleLine(subtitle, 500, nameof(subtitle));
        Language = CatalogLanguage.Canonicalize(language, nameof(language));
        Publisher = CatalogText.OptionalSingleLine(publisher, 300, nameof(publisher));
        PublicationPlace = CatalogText.OptionalSingleLine(publicationPlace, 200, nameof(publicationPlace));
        PublicationYear = publicationYear;
        EditionNumber = editionNumber;
        EditionStatement = CatalogText.OptionalSingleLine(
            editionStatement,
            120,
            nameof(editionStatement));
        PageCount = pageCount;
        DurationSeconds = durationSeconds;
        SeriesTitle = seriesAndSize.SeriesTitle;
        SeriesNumber = seriesAndSize.SeriesNumber;
        HeightMillimetres = seriesAndSize.HeightMillimetres;
        UpdatedAt = now;
    }

    private static CatalogEditionFormat ToContractFormat(EditionFormat format) =>
        format switch
        {
            EditionFormat.Print => CatalogEditionFormat.Print,
            EditionFormat.EBook => CatalogEditionFormat.EBook,
            EditionFormat.Audiobook => CatalogEditionFormat.Audiobook,
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
}

internal enum EditionFormat
{
    Print,
    EBook,
    Audiobook,
}
