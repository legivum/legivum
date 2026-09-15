using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;
using Microsoft.Extensions.Options;

namespace Legivum.Modules.Intake.Infrastructure;

internal sealed partial class GoogleBooksGdataIsbnMetadataProvider(
    HttpClient httpClient,
    IOptions<GoogleBooksGdataOptions> options,
    GoogleBooksGdataRequestGate requestGate) : IIsbnMetadataSource
{
    internal const int MaximumResponseBytes = 128 * 1024;
    public int Priority => 100;

    public async Task<IsbnMetadataProviderResult> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalIsbn);
        if (!options.Value.Enabled)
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
                $"books/feeds/volumes?q={Uri.EscapeDataString($"isbn:{canonicalIsbn}")}&max-results=5&alt=json");
            request.Headers.UserAgent.ParseAdd("Legivum/1.0 (+https://github.com/legivum/legivum)");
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
            GoogleBooksFeedResponse? result = JsonSerializer.Deserialize<GoogleBooksFeedResponse>(payload);
            deadline.Token.ThrowIfCancellationRequested();

            foreach (GoogleBooksEntry entry in result?.Feed?.Entries ?? [])
            {
                if (!ContainsExactIsbn(entry.Identifiers, canonicalIsbn))
                {
                    continue;
                }

                string? title = Clean(entry.Title?.Value, 500);
                if (title is null)
                {
                    return IsbnMetadataProviderResult.Unavailable();
                }

                IReadOnlyList<string> publishers = CleanValues(entry.Publishers, 5, 300);
                IReadOnlyList<string> languages = CleanValues(entry.Languages, 5, 20);
                return IsbnMetadataProviderResult.Found(new IsbnMetadataProviderCandidate(
                    canonicalIsbn,
                    title,
                    null,
                    CleanValues(entry.Creators, 20, 300),
                    publishers.Count == 0 ? null : publishers[0],
                    ParseYear(entry.Dates),
                    ParsePageCount(entry.Formats),
                    languages.Count == 0 ? null : languages[0],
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
        IReadOnlyList<GoogleBooksText>? identifiers,
        string canonicalIsbn) =>
        identifiers?.Any(identifier =>
            CatalogIsbnValidator.TryCanonicalize(
                identifier.Value?.Replace("ISBN:", string.Empty, StringComparison.OrdinalIgnoreCase) ?? string.Empty,
                out string parsed) &&
            string.Equals(parsed, canonicalIsbn, StringComparison.Ordinal)) == true;

    private static IReadOnlyList<string> CleanValues(
        IReadOnlyList<GoogleBooksText>? values,
        int maximumCount,
        int maximumLength) =>
        [.. (values ?? [])
            .Select(value => Clean(value.Value, maximumLength))
            .Where(value => value is not null)
            .Select(value => value!)
            .Distinct(StringComparer.Ordinal)
            .Take(maximumCount)];

    private static int? ParseYear(IReadOnlyList<GoogleBooksText>? dates)
    {
        foreach (string value in CleanValues(dates, 5, 40))
        {
            Match match = YearRegex().Match(value);
            if (match.Success &&
                int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int year) &&
                year is >= 1000 and <= 9999)
            {
                return year;
            }
        }
        return null;
    }

    private static int? ParsePageCount(IReadOnlyList<GoogleBooksText>? formats)
    {
        foreach (string value in CleanValues(formats, 10, 80))
        {
            Match match = PageCountRegex().Match(value);
            if (match.Success &&
                int.TryParse(
                    match.Groups["count"].Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int count) &&
                count is > 0 and <= 100_000)
            {
                return count;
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

    [GeneratedRegex(@"\b\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"\b(?<count>\d{1,6})\s+pages?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PageCountRegex();

    private sealed record GoogleBooksFeedResponse(
        [property: JsonPropertyName("feed")] GoogleBooksFeed? Feed);

    private sealed record GoogleBooksFeed(
        [property: JsonPropertyName("entry")] IReadOnlyList<GoogleBooksEntry>? Entries);

    private sealed record GoogleBooksEntry(
        [property: JsonPropertyName("title")] GoogleBooksText? Title,
        [property: JsonPropertyName("dc$creator")] IReadOnlyList<GoogleBooksText>? Creators,
        [property: JsonPropertyName("dc$publisher")] IReadOnlyList<GoogleBooksText>? Publishers,
        [property: JsonPropertyName("dc$date")] IReadOnlyList<GoogleBooksText>? Dates,
        [property: JsonPropertyName("dc$format")] IReadOnlyList<GoogleBooksText>? Formats,
        [property: JsonPropertyName("dc$identifier")] IReadOnlyList<GoogleBooksText>? Identifiers,
        [property: JsonPropertyName("dc$language")] IReadOnlyList<GoogleBooksText>? Languages);

    private sealed record GoogleBooksText(
        [property: JsonPropertyName("$t")] string? Value);
}
