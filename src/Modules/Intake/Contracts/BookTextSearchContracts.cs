namespace Legivum.Modules.Intake.Contracts;

public sealed record BookTextSearchResponse(
    string Status,
    IReadOnlyList<IntakeBookCandidate> Candidates);

// A book that may be the one described by the given words. Unlike an ISBN
// match it is a guess, so the reader picks one.
public sealed record IntakeBookCandidate(
    string? Isbn,
    string Title,
    string? Subtitle,
    string? EditionLanguage,
    string? Publisher,
    string? PublicationPlace,
    int? PublicationYear,
    int? PageCount,
    int? EditionNumber,
    string? EditionStatement,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    string Format,
    Guid? SharedEditionId,
    string Provider,
    string? SourceUrl,
    string? SeriesTitle = null,
    string? SeriesNumber = null,
    int? HeightMillimetres = null);
