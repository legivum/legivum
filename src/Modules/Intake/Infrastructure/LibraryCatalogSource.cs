using System.Collections.Specialized;
using System.Globalization;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;

namespace Legivum.Modules.Intake.Infrastructure;

// Looks books up in the configured library's catalogue. Such records name the
// translator and the printing, which general book databases rarely do.
internal sealed partial class LibraryCatalogSource(
    IZ3950Client client,
    LibraryCatalogOptions options,
    LibraryCatalogRequestGate requestGate) : IIsbnMetadataSource, IBookTextSearchSource
{
    private const int MaximumRecords = 10;

    // Asked before general book databases: its records are more complete.
    public int Priority => -10;

    public async Task<IsbnMetadataProviderResult> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<MarcRecord>? found = await FindAsync(
            [new Z3950Term(Z3950Term.Isbn, canonicalIsbn)],
            cancellationToken);
        if (found is null)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
        IntakeBookCandidate? match = found
            .Where(record => Isbns(record).Any(isbn => BookIsbn.AreSame(isbn, canonicalIsbn)))
            .Select(record => Map(record, options.Name!))
            .OfType<IntakeBookCandidate>()
            .FirstOrDefault();
        return match is null
            ? IsbnMetadataProviderResult.NotFound()
            : IsbnMetadataProviderResult.Found(new IsbnMetadataProviderCandidate(
                canonicalIsbn,
                match.Title,
                match.Subtitle,
                match.Authors,
                match.Publisher,
                match.PublicationYear,
                match.PageCount,
                match.EditionLanguage,
                null,
                match.Provider,
                match.Translators,
                match.PublicationPlace,
                match.SeriesTitle,
                match.SeriesNumber,
                match.HeightMillimetres));
    }

    // The catalogue neither ranks nor forgives misread words: all must occur.
    public async Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
        IReadOnlyList<string> words,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<MarcRecord>? found = await FindAsync(
            [.. words.Select(word => new Z3950Term(Z3950Term.AnyField, word))],
            cancellationToken);
        return found is null
            ? null
            : [.. found
                .Select(record => Map(record, options.Name!))
                .OfType<IntakeBookCandidate>()];
    }

    // `null` when the catalogue could not be asked.
    private async Task<IReadOnlyList<MarcRecord>?> FindAsync(
        IReadOnlyList<Z3950Term> terms,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(requestGate.TotalLookupTimeout);
        try
        {
            using MetadataSourceRequestGate.RequestLease? lease =
                await requestGate.TryAcquireAsync(deadline.Token);
            if (lease is null)
            {
                return null;
            }
            IReadOnlyList<byte[]> records = await client.SearchAsync(
                terms,
                MaximumRecords,
                deadline.Token);
            return [.. records
                .Select(record => MarcRecord.TryParse(record))
                .OfType<MarcRecord>()];
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception) when (
            exception is SocketException or IOException or InvalidDataException)
        {
            return null;
        }
    }

    internal static IntakeBookCandidate? Map(MarcRecord record, string provider)
    {
        string? title = Clean(record.First("245", 'a'), 500);
        string? fixedFields = record.Control("008");
        string? format = Format(record, fixedFields);
        if (title is null || format is null)
        {
            return null;
        }
        string? language = Language(fixedFields is { Length: >= 38 } ? fixedFields[35..38] : null) ??
            Language(record.First("041", 'a'));
        string? edition = Clean(record.First("250", 'a'), 120);
        // Some libraries put the number of pages there.
        if (PageCountOnlyRegex().IsMatch(edition ?? string.Empty))
        {
            edition = null;
        }
        string[] translators = [.. People(record, "700", role => TranslatorRoleRegex().IsMatch(role))
            .DefaultIfEmpty(Translator(record.First("245", 'c')))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Take(16)];

        string? publisher = Clean(record.First("264", 'b') ?? record.First("260", 'b'), 300);
        (string? series, string? number) = MarcSeries.Read(
            MarcSeries.Tags.SelectMany(record.Data).Select(field => (
                field.FirstOrDefault(subfield => subfield.Code == 'a')?.Value,
                field.FirstOrDefault(subfield => subfield.Code == 'v')?.Value)),
            publisher);

        return new IntakeBookCandidate(
            Isbns(record).OrderByDescending(isbn => isbn.Length).FirstOrDefault(),
            title,
            Clean(record.First("245", 'b'), 500),
            language,
            publisher,
            Place(record.First("264", 'a') ?? record.First("260", 'a')),
            Number(YearRegex(), record.First("264", 'c') ?? record.First("260", 'c')) ??
                Number(YearRegex(), fixedFields is { Length: >= 11 } ? fixedFields[7..11] : null),
            Number(PageCountRegex(), record.First("300", 'a')),
            Number(EditionNumberRegex(), edition),
            edition,
            People(record, "100", _ => true)
                .Concat(People(record, "700", role => AuthorRoleRegex().IsMatch(role)))
                .Distinct(StringComparer.Ordinal).Take(16).ToArray(),
            translators,
            format,
            null,
            provider,
            null,
            series,
            number,
            MarcSeries.HeightMillimetres(record.First("300", 'c')));
    }

    // A citation names less than a record, but enough to recognize the book.
    internal static IntakeBookCandidate? MapCitation(NameValueCollection citation)
    {
        string[] title = (citation["rft.title"] ?? string.Empty).Split(" : ", 2);
        return Clean(title[0], 500) is not string name || citation["rft.genre"] is not "book"
            ? null
            : new IntakeBookCandidate(
                CatalogIsbnValidator.TryCanonicalize(citation["rft.isbn"] ?? string.Empty, out string isbn)
                    ? isbn
                    : null,
                name,
                title.Length > 1 ? Clean(title[1], 500) : null,
                null,
                null,
                null,
                Number(YearRegex(), citation["rft.date"]),
                null,
                null,
                null,
                [.. (citation.GetValues("rft.au") ?? [])
                    .Select(author => Clean(author, 300))
                    .OfType<string>()
                    .Select(NaturalOrder)
                    .Take(16)],
                [],
                "Print",
                null,
                string.Empty,
                null);
    }

    private static string? Language(string? code) =>
        code is { Length: 3 } && code.All(char.IsAsciiLetterLower) ? code : null;

    // "Paulo Coelho ; çev.: Özdemir İnce": often the only place that says it.
    private static string? Translator(string? responsibility)
    {
        string? name = Clean(TranslatorStatementRegex().Match(responsibility ?? string.Empty).Groups[1].Value, 300);
        return name is null || name.Contains(':', StringComparison.Ordinal) ? null : name;
    }

    // Films, music and maps are catalogued beside the books about them.
    private static string? Format(MarcRecord record, string? fixedFields) => record.Type switch
    {
        'a' or 't' => fixedFields is { Length: > 23 } && fixedFields[23] is ('o' or 's') ? "EBook" : "Print",
        'i' => "Audiobook",
        _ => null,
    };

    // A record may list the ten-digit form, a paperback and the whole set.
    private static IEnumerable<string> Isbns(MarcRecord record) =>
        record.Data("020")
            .SelectMany(field => field)
            .Where(subfield => subfield.Code == 'a')
            // Often followed by a note such as "(paperback)".
            .Select(subfield => CatalogIsbnValidator.TryCanonicalize(
                subfield.Value.Split(' ', 2)[0],
                out string canonical)
                ? canonical
                : null)
            .OfType<string>();

    private static IEnumerable<string> People(
        MarcRecord record,
        string tag,
        Func<string, bool> hasRole) =>
        record.Data(tag)
            .Where(field => hasRole(string.Join(
                ' ',
                field.Where(subfield => subfield.Code is 'e' or '4').Select(subfield => subfield.Value))))
            .Select(field => Clean(field.FirstOrDefault(subfield => subfield.Code == 'a')?.Value, 300))
            .OfType<string>()
            .Select(NaturalOrder);

    // "Atay, Oğuz" is how catalogues file a name; readers write it forwards.
    private static string NaturalOrder(string name)
    {
        string[] parts = name.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 ? $"{parts[1]} {parts[0]}" : name;
    }

    private static int? Number(Regex pattern, string? text)
    {
        Match match = pattern.Match(text ?? string.Empty);
        return match.Success &&
            int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out int value) &&
            value > 0
                ? value
                : null;
    }

    // Brackets mark a place the cataloguer supplied; "S.l." and "Y.y." stand
    // for a place nobody knows.
    internal static string? Place(string? value)
    {
        string? place = Clean(value?.Replace("[", string.Empty, StringComparison.Ordinal)
            .Replace("]", string.Empty, StringComparison.Ordinal), 200);
        return place is null || UnknownPlaceRegex().IsMatch(place) ? null : place;
    }

    private static string? Clean(string? value, int maximumLength)
    {
        string? cleaned = value?.Trim().TrimEnd('/', ':', ';', ',', '=').TrimEnd();
        // A closing period ends the field, except after an initial ("Tolkien, J.").
        if (cleaned is { Length: > 3 } && cleaned[^1] == '.' && cleaned[^3] is not (' ' or '.'))
        {
            cleaned = cleaned[..^1];
        }
        return string.IsNullOrWhiteSpace(cleaned) ||
            cleaned.Length > maximumLength ||
            cleaned.Any(char.IsControl)
                ? null
                : cleaned;
    }

    [GeneratedRegex(@"(?<!\d)(1[4-9]\d{2}|20\d{2})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"(?<!\d)(\d{1,5})(?!\d)\s*(?:s\b|p\b|sayfa|pages?|syf)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PageCountRegex();

    [GeneratedRegex(@"^\d{1,5}\s*(?:s|p|sayfa|pages?|syf)\.?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PageCountOnlyRegex();

    [GeneratedRegex(@"(?:^|[\s;])[çÇ]ev(?:iren(?:ler)?(?:\s*:|(?=\s))|\.\s*:?|iri\s*:)\s*([^;/\[\]]+)", RegexOptions.CultureInvariant)]
    private static partial Regex TranslatorStatementRegex();

    [GeneratedRegex(@"^(?:s\.? ?l|y\.? ?y)\b\.?|not identified|belirlenemedi", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnknownPlaceRegex();

    [GeneratedRegex(@"^(\d{1,4})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex EditionNumberRegex();

    [GeneratedRegex(@"^aut\b|\bauthor|\byazar", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorRoleRegex();

    [GeneratedRegex(@"\btrl\b|translat|[çÇ]ev", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TranslatorRoleRegex();
}
