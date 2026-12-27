using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;
using Microsoft.Extensions.Options;

namespace Legivum.Modules.Intake.Infrastructure;

internal sealed partial class KygmIsbnMetadataProvider(
    HttpClient httpClient,
    IOptions<KygmCatalogOptions> options,
    KygmCatalogRequestGate requestGate) : IIsbnMetadataSource
{
    internal const int MaximumSearchResponseBytes = 128 * 1024;
    internal const int MaximumRecordResponseBytes = 256 * 1024;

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

            string? biblioNumber = await FindBiblioNumberAsync(canonicalIsbn, deadline.Token);
            if (biblioNumber is null)
            {
                return IsbnMetadataProviderResult.NotFound();
            }

            IsbnMetadataProviderCandidate? candidate = await ReadRecordAsync(
                canonicalIsbn,
                biblioNumber,
                deadline.Token);
            return candidate is null
                ? IsbnMetadataProviderResult.Unavailable()
                : IsbnMetadataProviderResult.Found(candidate);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or InvalidDataException or XmlException)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
    }

    private async Task<string?> FindBiblioNumberAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"cgi-bin/koha/opac-search.pl?q=nb%3A{Uri.EscapeDataString(canonicalIsbn)}&format=rss2");
        request.Headers.UserAgent.ParseAdd("Legivum/1.0 (+https://github.com/legivum/legivum)");
        using HttpResponseMessage response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException("The catalog search failed.");
        }

        byte[] payload = await BoundedHttpContentReader.ReadAsync(
            response.Content,
            MaximumSearchResponseBytes,
            cancellationToken);
        XDocument document = ReadXml(payload, MaximumSearchResponseBytes);
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        XElement? item = document
            .Descendants("item")
            .FirstOrDefault(element => element
                .Elements(dc + "identifier")
                .Any(identifier => IdentifierMatches(identifier.Value, canonicalIsbn)));
        return item is null ? null : ParseBiblioNumber(item.Element("link")?.Value);
    }

    private async Task<IsbnMetadataProviderCandidate?> ReadRecordAsync(
        string canonicalIsbn,
        string biblioNumber,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"cgi-bin/koha/opac-export.pl?op=export&bib={biblioNumber}&format=marcxml");
        request.Headers.UserAgent.ParseAdd("Legivum/1.0 (+https://github.com/legivum/legivum)");
        using HttpResponseMessage response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException("The catalog record export failed.");
        }

        byte[] payload = await BoundedHttpContentReader.ReadAsync(
            response.Content,
            MaximumRecordResponseBytes,
            cancellationToken);
        XDocument document = ReadXml(payload, MaximumRecordResponseBytes);
        XNamespace marc = "http://www.loc.gov/MARC21/slim";
        XElement? record = document.Root?.Name == marc + "record"
            ? document.Root
            : document.Descendants(marc + "record").FirstOrDefault();
        if (record is null || !RecordContainsIsbn(record, marc, canonicalIsbn))
        {
            return null;
        }

        string? title = Subfield(record, marc, "245", "a");
        if (title is null)
        {
            return null;
        }

        string? responsibility = Subfield(record, marc, "245", "c");
        IReadOnlyList<string> authors = Fields(record, marc, "100", "a");
        IReadOnlyList<string> translators = Translators(record, marc, responsibility);
        string? publisher = Subfield(record, marc, "264", "b") ??
            Subfield(record, marc, "260", "b");
        string? publicationText = Subfield(record, marc, "264", "c") ??
            Subfield(record, marc, "260", "c");

        (string? series, string? number) = MarcSeries.Read(
            MarcSeries.Tags.SelectMany(tag => record.Elements(marc + "datafield")
                .Where(field => (string?)field.Attribute("tag") == tag))
                .Select(field => (FirstOf(field, marc, "a"), FirstOf(field, marc, "v"))),
            publisher);

        return new IsbnMetadataProviderCandidate(
            canonicalIsbn,
            title,
            Subfield(record, marc, "245", "b"),
            authors,
            publisher,
            ParseYear(publicationText),
            ParsePageCount(Subfield(record, marc, "300", "a")),
            Subfield(record, marc, "041", "a"),
            $"https://koha.ekutuphane.gov.tr/cgi-bin/koha/opac-detail.pl?biblionumber={biblioNumber}",
            "KYGM",
            translators,
            LibraryCatalogSource.Place(
                Subfield(record, marc, "264", "a") ?? Subfield(record, marc, "260", "a")),
            series,
            number,
            MarcSeries.HeightMillimetres(Subfield(record, marc, "300", "c")));
    }

    private static string? FirstOf(XElement field, XNamespace marc, string code) =>
        field.Elements(marc + "subfield")
            .FirstOrDefault(subfield => (string?)subfield.Attribute("code") == code)?.Value;

    private static XDocument ReadXml(byte[] payload, int maximumCharacters)
    {
        using var stream = new MemoryStream(payload, writable: false);
        using XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = maximumCharacters,
            XmlResolver = null,
        });
        return XDocument.Load(reader, LoadOptions.None);
    }

    private static bool IdentifierMatches(string value, string canonicalIsbn) =>
        CatalogIsbnValidator.TryCanonicalize(value.Replace("ISBN:", string.Empty, StringComparison.OrdinalIgnoreCase), out string parsed) &&
        string.Equals(parsed, canonicalIsbn, StringComparison.Ordinal);

    private static string? ParseBiblioNumber(string? link)
    {
        if (!Uri.TryCreate(link?.Trim(), UriKind.Absolute, out Uri? uri) ||
            !string.Equals(uri.Host, "koha.ekutuphane.gov.tr", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        Match match = BiblioNumberRegex().Match(uri.Query);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static bool RecordContainsIsbn(
        XElement record,
        XNamespace marc,
        string canonicalIsbn) =>
        Fields(record, marc, "020", "a").Any(value =>
            CatalogIsbnValidator.TryCanonicalize(value, out string parsed) &&
            string.Equals(parsed, canonicalIsbn, StringComparison.Ordinal));

    private static string? Subfield(
        XElement record,
        XNamespace marc,
        string tag,
        string code)
    {
        IReadOnlyList<string> values = Fields(record, marc, tag, code);
        return values.Count > 0 ? values[0] : null;
    }

    private static IReadOnlyList<string> Fields(
        XElement record,
        XNamespace marc,
        string tag,
        string code) =>
        [.. record.Elements(marc + "datafield")
            .Where(field => string.Equals((string?)field.Attribute("tag"), tag, StringComparison.Ordinal))
            .SelectMany(field => field.Elements(marc + "subfield"))
            .Where(field => string.Equals((string?)field.Attribute("code"), code, StringComparison.Ordinal))
            .Select(field => Clean(field.Value, 500))
            .Where(value => value is not null)
            .Select(value => value!)
            .Distinct(StringComparer.Ordinal)];

    private static IReadOnlyList<string> Translators(
        XElement record,
        XNamespace marc,
        string? responsibility)
    {
        Match statementMatch = TranslatorStatementRegex().Match(responsibility ?? string.Empty);
        if (statementMatch.Success)
        {
            string? statementName = Clean(statementMatch.Groups[1].Value, 300);
            if (statementName is not null)
            {
                return [statementName];
            }
        }

        return [.. record.Elements(marc + "datafield")
            .Where(field => string.Equals((string?)field.Attribute("tag"), "700", StringComparison.Ordinal))
            .Where(field => field.Elements(marc + "subfield")
                .Any(subfield => string.Equals((string?)subfield.Attribute("code"), "e", StringComparison.Ordinal) &&
                    TranslatorRoleRegex().IsMatch(subfield.Value)))
            .SelectMany(field => field.Elements(marc + "subfield"))
            .Where(field => string.Equals((string?)field.Attribute("code"), "a", StringComparison.Ordinal))
            .Select(field => Clean(field.Value, 300))
            .Where(value => value is not null)
            .Select(value => value!)
            .Distinct(StringComparer.Ordinal)];
    }

    private static int? ParseYear(string? value)
    {
        Match match = YearRegex().Match(value ?? string.Empty);
        return match.Success && int.TryParse(match.Value, CultureInfo.InvariantCulture, out int year)
            ? year
            : null;
    }

    private static int? ParsePageCount(string? value)
    {
        Match match = PageCountRegex().Match(value ?? string.Empty);
        return match.Success &&
            int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out int pages) &&
            pages is >= 1 and <= 10_000_000
                ? pages
                : null;
    }

    private static string? Clean(string? value, int maximumLength)
    {
        string? cleaned = value?.Trim().TrimEnd('/', ':', ';', ',').TrimEnd();
        return string.IsNullOrWhiteSpace(cleaned) ||
            cleaned.Length > maximumLength ||
            cleaned.IndexOfAny('\r', '\n', '\0') >= 0
                ? null
                : cleaned;
    }

    [GeneratedRegex(@"(?:^|[?&])biblionumber=(\d{1,12})(?:&|$)", RegexOptions.CultureInvariant)]
    private static partial Regex BiblioNumberRegex();

    [GeneratedRegex(@"[Çç]evir(?:en|i|isi)?\s*:\s*([^;/]+)", RegexOptions.CultureInvariant)]
    private static partial Regex TranslatorStatementRegex();

    [GeneratedRegex(@"[Çç]evir|translator", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TranslatorRoleRegex();

    [GeneratedRegex(@"(?<!\d)\d{4}(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"(?<!\d)(\d{1,7})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex PageCountRegex();
}
