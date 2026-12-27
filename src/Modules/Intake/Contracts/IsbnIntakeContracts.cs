namespace Legivum.Modules.Intake.Contracts;

public sealed record IsbnIntakeLookupResponse(
    string Status,
    IsbnIntakeCandidate? Candidate);

public sealed record IsbnIntakeCandidate(
    string Isbn,
    string Title,
    string? Subtitle,
    string? TitleLanguage,
    string? EditionLanguage,
    string? Publisher,
    string? PublicationPlace,
    int? PublicationYear,
    int? PageCount,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    string Format,
    Guid? SharedEditionId,
    string Provider,
    IReadOnlyList<IntakeFieldSource> Sources,
    string? SeriesTitle = null,
    string? SeriesNumber = null,
    int? HeightMillimetres = null);

public sealed record IntakeFieldSource(
    string Field,
    string Provider,
    string? SourceUrl);

public enum IsbnMetadataProviderStatus
{
    Found = 1,
    NotFound = 2,
    Unavailable = 3,
}

public sealed record IsbnMetadataProviderCandidate(
    string Isbn,
    string Title,
    string? Subtitle,
    IReadOnlyList<string> Authors,
    string? Publisher,
    int? PublicationYear,
    int? PageCount,
    string? Language,
    string? SourceUrl,
    string Provider,
    IReadOnlyList<string> Translators,
    string? PublicationPlace = null,
    string? SeriesTitle = null,
    string? SeriesNumber = null,
    int? HeightMillimetres = null);

public sealed record IsbnMetadataProviderResult(
    IsbnMetadataProviderStatus Status,
    IsbnMetadataProviderCandidate? Candidate)
{
    public static IsbnMetadataProviderResult Found(IsbnMetadataProviderCandidate candidate) =>
        new(IsbnMetadataProviderStatus.Found, candidate);

    public static IsbnMetadataProviderResult NotFound() =>
        new(IsbnMetadataProviderStatus.NotFound, null);

    public static IsbnMetadataProviderResult Unavailable() =>
        new(IsbnMetadataProviderStatus.Unavailable, null);
}

public interface IIsbnMetadataProvider
{
    Task<IsbnMetadataProviderResult> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken);
}
