using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;

namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class GoogleBooksIsbnMetadataProvider(
    HttpClient httpClient,
    GoogleBooksCredential credential,
    GoogleBooksRequestGate requestGate) : IIsbnMetadataSource
{
    internal const int MaximumResponseBytes = 128 * 1024;
    public int Priority => 100;

    public async Task<IsbnMetadataProviderResult> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalIsbn);
        if (credential.Value is null)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(requestGate.TotalLookupTimeout);
        try
        {
            using MetadataSourceRequestGate.RequestLease? requestLease =
                await requestGate.TryAcquireAsync(deadline.Token);
            if (requestLease is null)
            {
                return IsbnMetadataProviderResult.Unavailable();
            }

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"books/v1/volumes?q={Uri.EscapeDataString($"isbn:{canonicalIsbn}")}" +
                "&maxResults=10&printType=books&projection=lite");
            request.Headers.UserAgent.ParseAdd(
                "Legivum/1.0 (+https://github.com/legivum/legivum)");
            request.Headers.TryAddWithoutValidation("X-Goog-Api-Key", credential.Value);
            using HttpResponseMessage response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                deadline.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return IsbnMetadataProviderResult.NotFound();
            }
            if (!response.IsSuccessStatusCode)
            {
                return IsbnMetadataProviderResult.Unavailable();
            }

            byte[] payload = await BoundedHttpContentReader.ReadAsync(
                response.Content,
                MaximumResponseBytes,
                deadline.Token);
            GoogleBooksResponse? result = JsonSerializer.Deserialize<GoogleBooksResponse>(payload);
            deadline.Token.ThrowIfCancellationRequested();
            foreach (GoogleBooksVolume volume in (result?.Items ?? []).Take(10))
            {
                GoogleBooksVolumeInfo? info = volume.VolumeInfo;
                if (info is null || !ContainsExactIsbn(info.Identifiers, canonicalIsbn))
                {
                    continue;
                }
                string? title = Clean(info.Title, 500);
                if (title is null)
                {
                    return IsbnMetadataProviderResult.Unavailable();
                }
                return IsbnMetadataProviderResult.Found(new IsbnMetadataProviderCandidate(
                    canonicalIsbn,
                    title,
                    Clean(info.Subtitle, 500),
                    CleanList(info.Authors, 20, 300),
                    Clean(info.Publisher, 300),
                    ParseYear(info.PublishedDate),
                    info.PageCount is >= 1 and <= 10_000_000 ? info.PageCount : null,
                    Clean(info.Language, 30),
                    $"https://books.google.com/books?vid=ISBN{canonicalIsbn}",
                    "GoogleBooks",
                    []));
            }
            return IsbnMetadataProviderResult.NotFound();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or InvalidDataException or JsonException)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
    }

    private static bool ContainsExactIsbn(
        IReadOnlyList<GoogleBooksIdentifier>? identifiers,
        string canonicalIsbn) =>
        identifiers?.Any(identifier =>
            CatalogIsbnValidator.TryCanonicalize(identifier.Identifier ?? string.Empty, out string parsed) &&
            string.Equals(parsed, canonicalIsbn, StringComparison.Ordinal)) == true;

    private static IReadOnlyList<string> CleanList(
        IReadOnlyList<string>? values,
        int maximumCount,
        int maximumLength) =>
        [.. (values ?? [])
            .Select(value => Clean(value, maximumLength))
            .Where(value => value is not null)
            .Select(value => value!)
            .Distinct(StringComparer.Ordinal)
            .Take(maximumCount)];

    private static int? ParseYear(string? value)
    {
        if (value is null)
        {
            return null;
        }
        for (int index = 0; index <= value.Length - 4; index++)
        {
            if (int.TryParse(value.AsSpan(index, 4), out int year) && year is >= 1 and <= 9999)
            {
                return year;
            }
        }
        return null;
    }

    private static string? Clean(string? value, int maximumLength)
    {
        string? cleaned = value?.Trim();
        return string.IsNullOrEmpty(cleaned) || cleaned.Length > maximumLength ||
            cleaned.IndexOfAny('\r', '\n', '\0') >= 0
                ? null
                : cleaned;
    }

    private sealed record GoogleBooksResponse(
        [property: JsonPropertyName("items")] IReadOnlyList<GoogleBooksVolume>? Items);

    private sealed record GoogleBooksVolume(
        [property: JsonPropertyName("volumeInfo")] GoogleBooksVolumeInfo? VolumeInfo);

    private sealed record GoogleBooksVolumeInfo(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("subtitle")] string? Subtitle,
        [property: JsonPropertyName("authors")] IReadOnlyList<string>? Authors,
        [property: JsonPropertyName("publisher")] string? Publisher,
        [property: JsonPropertyName("publishedDate")] string? PublishedDate,
        [property: JsonPropertyName("industryIdentifiers")]
        IReadOnlyList<GoogleBooksIdentifier>? Identifiers,
        [property: JsonPropertyName("pageCount")] int? PageCount,
        [property: JsonPropertyName("language")] string? Language);

    private sealed record GoogleBooksIdentifier(
        [property: JsonPropertyName("identifier")] string? Identifier);
}
