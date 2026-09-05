using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Legivum.Modules.Intake.Contracts;
using Microsoft.Extensions.Options;

namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class OpenLibraryIsbnMetadataProvider(
    HttpClient httpClient,
    IOptions<OpenLibraryOptions> options,
    OpenLibraryRequestGate requestGate) : IIsbnMetadataProvider
{
    internal const int MaximumResponseBytes = 64 * 1024;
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
            using OpenLibraryRequestGate.RequestLease? requestLease =
                await requestGate.TryAcquireAsync(deadline.Token);
            if (requestLease is null)
            {
                return IsbnMetadataProviderResult.Unavailable();
            }

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"api/books?bibkeys={Uri.EscapeDataString($"ISBN:{canonicalIsbn}")}&jscmd=data&format=json");
            request.Headers.UserAgent.ParseAdd(BuildUserAgent(options.Value.Contact));
            using HttpResponseMessage response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                deadline.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return IsbnMetadataProviderResult.NotFound();
            }
            if (!response.IsSuccessStatusCode ||
                response.Content.Headers.ContentLength > MaximumResponseBytes)
            {
                return IsbnMetadataProviderResult.Unavailable();
            }

            byte[] payload = await ReadBoundedAsync(response.Content, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            Dictionary<string, OpenLibraryBook>? books =
                JsonSerializer.Deserialize<Dictionary<string, OpenLibraryBook>>(payload);
            deadline.Token.ThrowIfCancellationRequested();
            if (books is null ||
                !books.TryGetValue($"ISBN:{canonicalIsbn}", out OpenLibraryBook? book))
            {
                return IsbnMetadataProviderResult.NotFound();
            }

            IsbnMetadataProviderCandidate? candidate = Map(book, canonicalIsbn);
            deadline.Token.ThrowIfCancellationRequested();
            return candidate is null
                ? IsbnMetadataProviderResult.Unavailable()
                : IsbnMetadataProviderResult.Found(candidate);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or JsonException or InvalidDataException)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        await using Stream source = await content.ReadAsStreamAsync(cancellationToken);
        using var destination = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            int read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                return destination.ToArray();
            }
            if (destination.Length + read > MaximumResponseBytes)
            {
                throw new InvalidDataException("The provider response exceeded its bound.");
            }
            destination.Write(buffer, 0, read);
        }
    }

    private static IsbnMetadataProviderCandidate? Map(
        OpenLibraryBook book,
        string canonicalIsbn)
    {
        string? title = Clean(book.Title, 500);
        if (title is null)
        {
            return null;
        }

        return new IsbnMetadataProviderCandidate(
            canonicalIsbn,
            title,
            Clean(book.Subtitle, 500),
            CleanList(book.Authors, 16, 300),
            Clean(book.Publishers is { Count: > 0 } publishers
                ? publishers[0].Name
                : null, 300),
            ParsePublicationYear(book.PublishDate),
            book.PageCount is >= 1 and <= 10_000_000
                ? book.PageCount
                : null,
            null,
            $"https://openlibrary.org/isbn/{canonicalIsbn}");
    }

    private static IReadOnlyList<string> CleanList(
        IReadOnlyList<OpenLibraryNamedValue>? values,
        int maximumCount,
        int maximumLength) =>
        values is null
            ? []
            : [.. values.Take(maximumCount)
                .Select(value => Clean(value.Name, maximumLength))
                .Where(value => value is not null)
                .Select(value => value!)];

    private static int? ParsePublicationYear(string? value)
    {
        if (value is null)
        {
            return null;
        }
        for (int index = value.Length - 4; index >= 0; index--)
        {
            ReadOnlySpan<char> candidate = value.AsSpan(index, 4);
            if (candidate[0] is >= '0' and <= '9' &&
                candidate[1] is >= '0' and <= '9' &&
                candidate[2] is >= '0' and <= '9' &&
                candidate[3] is >= '0' and <= '9' &&
                int.TryParse(candidate, out int year) &&
                year is >= 1 and <= 9999)
            {
                return year;
            }
        }
        return null;
    }

    private static string? Clean(string? value, int maximumLength)
    {
        string? cleaned = value?.Trim();
        return string.IsNullOrEmpty(cleaned) ||
            cleaned.Length > maximumLength ||
            cleaned.IndexOfAny('\r', '\n', '\0') >= 0
                ? null
                : cleaned;
    }

    private static string BuildUserAgent(string? contact)
    {
        const string baseAgent =
            "Legivum/1.0 (+https://github.com/legivum/legivum)";
        if (string.IsNullOrWhiteSpace(contact) ||
            !OpenLibraryOptions.IsValidContact(contact))
        {
            return baseAgent;
        }
        var uri = new Uri(contact, UriKind.Absolute);
        return $"{baseAgent} (+{uri.AbsoluteUri})";
    }

    private sealed record OpenLibraryBook(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("subtitle")] string? Subtitle,
        [property: JsonPropertyName("authors")] IReadOnlyList<OpenLibraryNamedValue>? Authors,
        [property: JsonPropertyName("publishers")] IReadOnlyList<OpenLibraryNamedValue>? Publishers,
        [property: JsonPropertyName("publish_date")] string? PublishDate,
        [property: JsonPropertyName("number_of_pages")] int? PageCount);

    private sealed record OpenLibraryNamedValue(
        [property: JsonPropertyName("name")] string? Name);
}
