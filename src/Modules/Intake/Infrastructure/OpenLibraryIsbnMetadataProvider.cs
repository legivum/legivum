using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;
using Microsoft.Extensions.Options;

namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class OpenLibraryIsbnMetadataProvider(
    HttpClient httpClient,
    IOptions<OpenLibraryOptions> options,
    OpenLibraryRequestGate requestGate) : IIsbnMetadataSource, IRankedBookTextSearchSource
{
    internal const int MaximumResponseBytes = 64 * 1024;
    private const int MaximumEditionResponseBytes = 64 * 1024;
    private const int MaximumSearchResponseBytes = 128 * 1024;
    // Someone is standing with a book in hand. Waiting longer would not help:
    // Open Library gives up on a slow search itself, after about 10.6 seconds.
    private static readonly TimeSpan MaximumTextSearchTime = TimeSpan.FromSeconds(10);
    private const int MaximumWordsOfOneBook = 6;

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
                $"api/books?bibkeys={Uri.EscapeDataString($"ISBN:{canonicalIsbn}")}&jscmd=data&format=json");
            request.Headers.UserAgent.ParseAdd(BuildUserAgent(options.Value.Contact));
            using HttpResponseMessage response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                deadline.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return await LookupEditionAsync(canonicalIsbn, deadline.Token);
            }
            if (!response.IsSuccessStatusCode)
            {
                return IsbnMetadataProviderResult.Unavailable();
            }

            byte[] payload = await BoundedHttpContentReader.ReadAsync(
                response.Content,
                MaximumResponseBytes,
                deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            Dictionary<string, OpenLibraryBook>? books =
                JsonSerializer.Deserialize<Dictionary<string, OpenLibraryBook>>(payload);
            deadline.Token.ThrowIfCancellationRequested();
            if (books is null ||
                !books.TryGetValue($"ISBN:{canonicalIsbn}", out OpenLibraryBook? book))
            {
                return await LookupEditionAsync(canonicalIsbn, deadline.Token);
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

    // Any of the words may match; Open Library puts the best matches first and
    // picks the edition closest to the query, preferring Turkish ones.
    public async Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
        IReadOnlyList<string> words,
        CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            return null;
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(requestGate.TotalLookupTimeout < MaximumTextSearchTime
            ? requestGate.TotalLookupTimeout
            : MaximumTextSearchTime);
        // Letters and digits only, so no word can act as query syntax.
        string[] folded = [.. words.Select(BookText.Fold)];
        IReadOnlyList<IntakeBookCandidate>? likely =
            await AskSearchAsync(LikelyBooks(folded), deadline.Token, cancellationToken);
        // Slow or failing already: another question would only take longer.
        if (likely is null || folded.Length == 1 ||
            likely.Any(candidate => IsTitleSeen(folded, candidate)))
        {
            return likely;
        }
        if (AuthorSeen(folded, likely) is { } author)
        {
            return await AskSearchAsync(author, deadline.Token, cancellationToken) ?? likely;
        }
        // Perhaps a misread title without its author.
        return await AskSearchAsync(string.Join(" OR ", folded), deadline.Token, cancellationToken);
    }

    // Asking for any of the words makes Open Library rank every book that holds
    // one of them. With common English words it gives up before it is done. A
    // book with one word in its title and one in its author's name is far rarer,
    // and still found when the other words were misread.
    private static string LikelyBooks(string[] words)
    {
        string all = string.Join(" AND ", words);
        if (words.Length == 1)
        {
            return all;
        }
        string any = string.Join(" OR ", words);
        string titleAndAuthor = $"alternative_title:({any}) AND author_name:({any})";
        // Finds a title typed without its author. Long cover text always holds
        // words that belong to no book, so there it would only cost time.
        return words.Length <= MaximumWordsOfOneBook
            ? $"({titleAndAuthor}) OR ({all})"
            : titleAndAuthor;
    }

    // A book named after its author says only that the author was legible.
    private static bool IsTitleSeen(string[] words, IntakeBookCandidate candidate)
    {
        IReadOnlyList<string> title = BookText.SearchWords(candidate.Title);
        IReadOnlyList<string> author = BookText.ComparedWords(string.Join(' ', candidate.Authors));
        return BookText.Coverage(words, string.Join(' ', title)) >= BookTextSearchService.MinimumTitleCoverage &&
            title.Any(word => !author.Contains(BookText.Fold(word)));
    }

    // When every word belongs to one author's name, asks for that author's books
    // with the name spelled as Open Library spells it.
    private static string? AuthorSeen(string[] words, IReadOnlyList<IntakeBookCandidate> candidates) =>
        candidates
            .SelectMany(candidate => candidate.Authors)
            .Select(name => BookText.SearchWords(name).Select(BookText.Fold).ToArray())
            .Where(name => words.All(word => name.Any(part => BookText.Similar(word, part))))
            .Select(name => $"author_name:({string.Join(" AND ", name)})")
            .FirstOrDefault();

    /// <summary>`null` when Open Library failed or did not answer before the deadline.</summary>
    private async Task<IReadOnlyList<IntakeBookCandidate>?> AskSearchAsync(
        string query,
        CancellationToken deadline,
        CancellationToken cancellationToken)
    {
        try
        {
            using MetadataSourceRequestGate.RequestLease? lease =
                await requestGate.TryAcquireAsync(deadline);
            if (lease is null)
            {
                return null;
            }
            const string fields =
                "key,title,author_name,editions,editions.key,editions.title,editions.subtitle,editions.isbn," +
                "editions.publisher,editions.publish_date,editions.language";
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"search.json?q={Uri.EscapeDataString(query)}&fields={fields}&lang=tr&limit=10");
            request.Headers.UserAgent.ParseAdd(BuildUserAgent(options.Value.Contact));
            using HttpResponseMessage response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                deadline);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            byte[] payload = await BoundedHttpContentReader.ReadAsync(
                response.Content,
                MaximumSearchResponseBytes,
                deadline);
            return [.. (JsonSerializer.Deserialize<OpenLibraryTextSearchResponse>(payload)?.Documents ?? [])
                .Take(10)
                .OfType<OpenLibraryTextSearchDocument>()
                .Select(MapTextMatch)
                .OfType<IntakeBookCandidate>()];
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    private static IntakeBookCandidate? MapTextMatch(OpenLibraryTextSearchDocument document)
    {
        OpenLibraryTextSearchEdition? edition =
            document.Editions?.Documents is [{ } first, ..] ? first : null;
        string? title = Clean(edition?.Title, 500) ?? Clean(document.Title, 500);
        if (title is null)
        {
            return null;
        }
        string? isbn = (edition?.Isbns ?? [])
            .Select(value => CatalogIsbnValidator.TryCanonicalize(value, out string canonical)
                ? canonical
                : null)
            .OfType<string>()
            .OrderByDescending(value => value.Length)
            .FirstOrDefault();
        return new IntakeBookCandidate(
            isbn,
            title.TrimEnd('.', ' '),
            Clean(edition?.Subtitle, 500),
            Clean(FirstOrNull(edition?.Languages), 30),
            Clean(FirstOrNull(edition?.Publishers), 300),
            null,
            ParsePublicationYear(FirstOrNull(edition?.PublishDates)),
            null,
            null,
            null,
            CleanStrings(document.Authors, 16, 300),
            [],
            "Print",
            null,
            "OpenLibrary",
            isbn is null ? null : $"https://openlibrary.org/isbn/{isbn}");
    }

    private async Task<IsbnMetadataProviderResult> LookupEditionAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        using var isbnRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"isbn/{Uri.EscapeDataString(canonicalIsbn)}.json");
        isbnRequest.Headers.UserAgent.ParseAdd(BuildUserAgent(options.Value.Contact));
        using HttpResponseMessage isbnResponse = await httpClient.SendAsync(
            isbnRequest,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (isbnResponse.StatusCode == HttpStatusCode.NotFound)
        {
            return await LookupSearchAsync(canonicalIsbn, cancellationToken);
        }

        byte[] payload;
        if (isbnResponse.StatusCode == HttpStatusCode.Redirect)
        {
            Uri? target = isbnResponse.Headers.Location;
            if (!IsSafeEditionUrl(target))
            {
                return IsbnMetadataProviderResult.Unavailable();
            }

            using var editionRequest = new HttpRequestMessage(HttpMethod.Get, target);
            editionRequest.Headers.UserAgent.ParseAdd(BuildUserAgent(options.Value.Contact));
            using HttpResponseMessage editionResponse = await httpClient.SendAsync(
                editionRequest,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!editionResponse.IsSuccessStatusCode)
            {
                return IsbnMetadataProviderResult.Unavailable();
            }
            payload = await BoundedHttpContentReader.ReadAsync(
                editionResponse.Content,
                MaximumEditionResponseBytes,
                cancellationToken);
        }
        else if (isbnResponse.IsSuccessStatusCode)
        {
            payload = await BoundedHttpContentReader.ReadAsync(
                isbnResponse.Content,
                MaximumEditionResponseBytes,
                cancellationToken);
        }
        else
        {
            return IsbnMetadataProviderResult.Unavailable();
        }

        OpenLibraryEdition? edition = JsonSerializer.Deserialize<OpenLibraryEdition>(payload);
        if (edition is null || !HasExactIsbn(edition, canonicalIsbn))
        {
            return await LookupSearchAsync(canonicalIsbn, cancellationToken);
        }
        string? title = Clean(edition.Title, 500);
        if (title is null)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }

        var editionCandidate = new IsbnMetadataProviderCandidate(
            canonicalIsbn,
            title,
            Clean(edition.Subtitle, 500),
            [],
            Clean(edition.Publishers is { Count: > 0 } publishers
                ? publishers[0]
                : null, 300),
            ParsePublicationYear(edition.PublishDate),
            edition.PageCount is >= 1 and <= 10_000_000 ? edition.PageCount : null,
            null,
            $"https://openlibrary.org/isbn/{canonicalIsbn}",
            "OpenLibrary",
            [],
            Clean(FirstOrNull(edition.PublishPlaces), 200));

        // The exact-edition endpoint commonly contains only author keys. The
        // bounded Search API exposes display names for the same exact ISBN, so
        // use it as enrichment without making a Search outage discard valid
        // edition metadata.
        IsbnMetadataProviderResult enrichment =
            await LookupSearchAsync(canonicalIsbn, cancellationToken);
        if (enrichment is
            {
                Status: IsbnMetadataProviderStatus.Found,
                Candidate: { } searchCandidate,
            })
        {
            editionCandidate = editionCandidate with
            {
                Authors = searchCandidate.Authors,
                Language = searchCandidate.Language,
                Subtitle = editionCandidate.Subtitle ?? searchCandidate.Subtitle,
            };
        }

        return IsbnMetadataProviderResult.Found(editionCandidate);
    }

    private async Task<IsbnMetadataProviderResult> LookupSearchAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        const string fields =
            "title,subtitle,author_name,publisher,first_publish_year," +
            "number_of_pages_median,isbn,language";
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"search.json?isbn={Uri.EscapeDataString(canonicalIsbn)}" +
            $"&fields={fields}&limit=10");
        request.Headers.UserAgent.ParseAdd(BuildUserAgent(options.Value.Contact));
        using HttpResponseMessage response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return response.StatusCode == HttpStatusCode.NotFound
                ? IsbnMetadataProviderResult.NotFound()
                : IsbnMetadataProviderResult.Unavailable();
        }

        byte[] payload = await BoundedHttpContentReader.ReadAsync(
            response.Content,
            MaximumSearchResponseBytes,
            cancellationToken);
        OpenLibrarySearchResponse? search =
            JsonSerializer.Deserialize<OpenLibrarySearchResponse>(payload);
        OpenLibrarySearchDocument? document = search?.Documents?
            .Take(10)
            .FirstOrDefault(candidate => HasExactIsbn(candidate.Isbns, canonicalIsbn));
        if (document is null)
        {
            return IsbnMetadataProviderResult.NotFound();
        }

        string? title = Clean(document.Title, 500);
        if (title is null)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }

        return IsbnMetadataProviderResult.Found(new IsbnMetadataProviderCandidate(
            canonicalIsbn,
            title,
            Clean(document.Subtitle, 500),
            CleanStrings(document.Authors, 16, 300),
            Clean(FirstOrNull(document.Publishers), 300),
            document.FirstPublishYear is >= 1 and <= 9999
                ? document.FirstPublishYear
                : null,
            document.PageCount is >= 1 and <= 10_000_000
                ? document.PageCount
                : null,
            Clean(FirstOrNull(document.Languages), 30),
            $"https://openlibrary.org/isbn/{canonicalIsbn}",
            "OpenLibrary",
            []));
    }

    private static bool IsSafeEditionUrl(Uri? target) =>
        target is { IsAbsoluteUri: true } &&
        target.Scheme == Uri.UriSchemeHttps &&
        target.Host == "openlibrary.org" &&
        target.IsDefaultPort &&
        target.UserInfo.Length == 0 &&
        target.Query.Length == 0 &&
        target.Fragment.Length == 0 &&
        System.Text.RegularExpressions.Regex.IsMatch(
            target.AbsolutePath,
            @"^/books/OL[0-9]+M\.json$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static bool HasExactIsbn(OpenLibraryEdition edition, string canonicalIsbn) =>
        HasExactIsbn((edition.Isbn13 ?? []).Concat(edition.Isbn10 ?? []), canonicalIsbn);

    private static bool HasExactIsbn(IEnumerable<string>? isbns, string canonicalIsbn) =>
        (isbns ?? [])
            .Any(isbn => CatalogIsbnValidator.TryCanonicalize(isbn, out string parsed) &&
                string.Equals(parsed, canonicalIsbn, StringComparison.Ordinal));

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
            $"https://openlibrary.org/isbn/{canonicalIsbn}",
            "OpenLibrary",
            [],
            Clean(book.PublishPlaces is { Count: > 0 } places ? places[0].Name : null, 200));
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

    private static IReadOnlyList<string> CleanStrings(
        IReadOnlyList<string>? values,
        int maximumCount,
        int maximumLength) =>
        values is null
            ? []
            : [.. values.Take(maximumCount)
                .Select(value => Clean(value, maximumLength))
                .Where(value => value is not null)
                .Select(value => value!)];

    private static string? FirstOrNull(IReadOnlyList<string>? values) =>
        values is { Count: > 0 } ? values[0] : null;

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
        [property: JsonPropertyName("publish_places")] IReadOnlyList<OpenLibraryNamedValue>? PublishPlaces,
        [property: JsonPropertyName("publish_date")] string? PublishDate,
        [property: JsonPropertyName("number_of_pages")] int? PageCount);

    private sealed record OpenLibraryEdition(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("subtitle")] string? Subtitle,
        [property: JsonPropertyName("publishers")] IReadOnlyList<string>? Publishers,
        [property: JsonPropertyName("publish_places")] IReadOnlyList<string>? PublishPlaces,
        [property: JsonPropertyName("publish_date")] string? PublishDate,
        [property: JsonPropertyName("number_of_pages")] int? PageCount,
        [property: JsonPropertyName("isbn_13")] IReadOnlyList<string>? Isbn13,
        [property: JsonPropertyName("isbn_10")] IReadOnlyList<string>? Isbn10);

    private sealed record OpenLibrarySearchResponse(
        [property: JsonPropertyName("docs")]
        IReadOnlyList<OpenLibrarySearchDocument>? Documents);

    private sealed record OpenLibrarySearchDocument(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("subtitle")] string? Subtitle,
        [property: JsonPropertyName("author_name")] IReadOnlyList<string>? Authors,
        [property: JsonPropertyName("publisher")] IReadOnlyList<string>? Publishers,
        [property: JsonPropertyName("first_publish_year")] int? FirstPublishYear,
        [property: JsonPropertyName("number_of_pages_median")] int? PageCount,
        [property: JsonPropertyName("isbn")] IReadOnlyList<string>? Isbns,
        [property: JsonPropertyName("language")] IReadOnlyList<string>? Languages);

    private sealed record OpenLibraryTextSearchResponse(
        [property: JsonPropertyName("docs")]
        IReadOnlyList<OpenLibraryTextSearchDocument?>? Documents);

    private sealed record OpenLibraryTextSearchDocument(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("author_name")] IReadOnlyList<string>? Authors,
        [property: JsonPropertyName("editions")] OpenLibraryTextSearchEditions? Editions);

    private sealed record OpenLibraryTextSearchEditions(
        [property: JsonPropertyName("docs")]
        IReadOnlyList<OpenLibraryTextSearchEdition?>? Documents);

    private sealed record OpenLibraryTextSearchEdition(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("subtitle")] string? Subtitle,
        [property: JsonPropertyName("isbn")] IReadOnlyList<string>? Isbns,
        [property: JsonPropertyName("publisher")] IReadOnlyList<string>? Publishers,
        [property: JsonPropertyName("publish_date")] IReadOnlyList<string>? PublishDates,
        [property: JsonPropertyName("language")] IReadOnlyList<string>? Languages);

    private sealed record OpenLibraryNamedValue(
        [property: JsonPropertyName("name")] string? Name);
}
