using System.Collections.Specialized;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;

namespace Legivum.Modules.Intake.Infrastructure;

// Reads the web pages of toplukatalog.tr, which has no interface for programs.
// A page holds one record with its MARC fields, so one request is enough.
internal sealed partial class TurkishUnionCatalogSource(
    HttpClient httpClient,
    TurkishUnionCatalogRequestGate requestGate) : IIsbnMetadataSource, ILastResortBookTextSearchSource
{
    internal const string Provider = "Ulusal Toplu Katalog";
    internal const int MaximumResponseBytes = 1024 * 1024;
    private const int AllFields = 1;
    private const int IsbnField = 4;
    private const int MaximumWords = 6;

    // After the library the administrator chose, before general databases.
    public int Priority => -5;

    public async Task<IsbnMetadataProviderResult> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        if (!IsTurkish(canonicalIsbn))
        {
            return IsbnMetadataProviderResult.NotFound();
        }
        IReadOnlyList<IntakeBookCandidate>? found = await FindAsync(
            canonicalIsbn,
            IsbnField,
            cancellationToken);
        IntakeBookCandidate? match = found?.FirstOrDefault(book =>
            book.Isbn is not null && BookIsbn.AreSame(book.Isbn, canonicalIsbn));
        return (found, match) switch
        {
            (null, _) => IsbnMetadataProviderResult.Unavailable(),
            (_, null) => IsbnMetadataProviderResult.NotFound(),
            _ => IsbnMetadataProviderResult.Found(new IsbnMetadataProviderCandidate(
                canonicalIsbn,
                match.Title,
                match.Subtitle,
                match.Authors,
                match.Publisher,
                match.PublicationYear,
                match.PageCount,
                match.EditionLanguage,
                match.SourceUrl,
                match.Provider,
                match.Translators,
                match.PublicationPlace,
                match.SeriesTitle,
                match.SeriesNumber,
                match.HeightMillimetres)),
        };
    }

    public Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
        IReadOnlyList<string> words,
        CancellationToken cancellationToken) =>
        FindAsync(string.Join(' ', words.Take(MaximumWords)), AllFields, cancellationToken);

    // Turkey's registration groups: 605, 625, 975 and 9944.
    internal static bool IsTurkish(string canonicalIsbn) =>
        TurkishIsbnRegex().IsMatch(BookIsbn.Key(canonicalIsbn));

    // `null` when the catalogue could not be asked.
    private async Task<IReadOnlyList<IntakeBookCandidate>?> FindAsync(
        string keyword,
        int field,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(requestGate.TotalLookupTimeout);
        try
        {
            string search = $"?cwid=2&keyword={Uri.EscapeDataString(keyword)}&tokat_search_field={field}&order=0";
            (HttpStatusCode status, string page) = await ReadAsync(
                $"{search}&detailed=1&page=1",
                deadline.Token);
            // The site fails on the details of some records but still lists them.
            bool listed = status == HttpStatusCode.InternalServerError;
            if (listed)
            {
                (status, page) = await ReadAsync(search, deadline.Token);
            }
            if (status != HttpStatusCode.OK)
            {
                return null;
            }
            if (page.Contains("Kayıt Bulunamadı", StringComparison.Ordinal))
            {
                return [];
            }
            string source = new Uri(httpClient.BaseAddress!, search).AbsoluteUri;
            IntakeBookCandidate[] books =
                [.. (listed ? Listed(page) : Detailed(page))
                    .Select(book => book with { SourceUrl = source })];
            // A page without a record is not the page this code knows.
            return books.Length > 0 || RecordRegex().IsMatch(page) ? books : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or InvalidDataException)
        {
            return null;
        }
    }

    private async Task<(HttpStatusCode Status, string Page)> ReadAsync(
        string query,
        CancellationToken cancellationToken)
    {
        using MetadataSourceRequestGate.RequestLease? lease =
            await requestGate.TryAcquireAsync(cancellationToken);
        if (lease is null)
        {
            return (HttpStatusCode.ServiceUnavailable, string.Empty);
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, query);
        request.Headers.UserAgent.ParseAdd("Legivum/1.0 (+https://github.com/legivum/legivum)");
        using HttpResponseMessage response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            return (response.StatusCode, string.Empty);
        }
        byte[] page = await BoundedHttpContentReader.ReadAsync(
            response.Content,
            MaximumResponseBytes,
            cancellationToken);
        return (HttpStatusCode.OK, Encoding.UTF8.GetString(page));
    }

    private static IEnumerable<IntakeBookCandidate> Detailed(string page)
    {
        string text = WebUtility.HtmlDecode(RecordRegex().Match(page).Groups[1].Value);
        return MarcRecord.TryParseText(text) is MarcRecord record &&
            LibraryCatalogSource.Map(record, Provider) is IntakeBookCandidate book
                ? [book]
                : [];
    }

    // Every listed record carries a citation (OpenURL ContextObject in Span).
    private static IEnumerable<IntakeBookCandidate> Listed(string page) =>
        CitationRegex().Matches(page)
            .Select(match => HttpUtility.ParseQueryString(WebUtility.HtmlDecode(match.Groups[1].Value)))
            .Select(LibraryCatalogSource.MapCitation)
            .OfType<IntakeBookCandidate>()
            // Some libraries leave the year out.
            .OrderBy(book => book.PublicationYear is null)
            .Select(book => book with { Provider = Provider });

    [GeneratedRegex(@"^978(?:605|625|975|9944)", RegexOptions.CultureInvariant)]
    private static partial Regex TurkishIsbnRegex();

    // The same record also stands in a script, where its lines are escaped.
    [GeneratedRegex(@"<pre[^>]*>\s*(LDR .*?)</pre>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex RecordRegex();

    [GeneratedRegex(@"<span class=""Z3988"" title=""([^""]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex CitationRegex();
}
