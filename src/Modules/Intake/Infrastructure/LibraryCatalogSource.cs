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

    public async Task<IsbnMetadataProviderResult> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<IntakeBookCandidate>? found = await FindAsync(
            [new Z3950Term(Z3950Term.Isbn, canonicalIsbn)],
            cancellationToken);
        if (found is null)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
        IntakeBookCandidate? match = found.FirstOrDefault(candidate => candidate.Isbn == canonicalIsbn);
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
                match.Translators));
    }

    // The catalogue neither ranks nor forgives misread words: all must occur.
    public Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
        IReadOnlyList<string> words,
        CancellationToken cancellationToken) =>
        FindAsync(
            [.. words.Select(word => new Z3950Term(Z3950Term.AnyField, word))],
            cancellationToken);

    // `null` when the catalogue could not be asked.
    private async Task<IReadOnlyList<IntakeBookCandidate>?> FindAsync(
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
                .Select(record => record is null ? null : Map(record, options.Name!))
                .OfType<IntakeBookCandidate>()];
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
        if (title is null)
        {
            return null;
        }
        string? fixedFields = record.Control("008");
        string? language = fixedFields is { Length: >= 38 } ? fixedFields[35..38] : null;
        string? edition = Clean(record.First("250", 'a'), 120);

        return new IntakeBookCandidate(
            Isbn(record),
            title,
            Clean(record.First("245", 'b'), 500),
            language is not null && language.All(char.IsAsciiLetterLower) ? language : null,
            Clean(record.First("264", 'b') ?? record.First("260", 'b'), 300),
            Number(YearRegex(), record.First("264", 'c') ?? record.First("260", 'c')) ??
                Number(YearRegex(), fixedFields is { Length: >= 11 } ? fixedFields[7..11] : null),
            Number(PageCountRegex(), record.First("300", 'a')),
            Number(EditionNumberRegex(), edition),
            edition,
            People(record, "100", _ => true)
                .Concat(People(record, "700", role => AuthorRoleRegex().IsMatch(role)))
                .Distinct(StringComparer.Ordinal).Take(16).ToArray(),
            People(record, "700", role => TranslatorRoleRegex().IsMatch(role))
                .Distinct(StringComparer.Ordinal).Take(16).ToArray(),
            "Print",
            null,
            provider,
            null);
    }

    private static string? Isbn(MarcRecord record)
    {
        foreach (MarcRecord.Subfield subfield in record.Data("020").SelectMany(field => field))
        {
            // Often followed by a note such as "(paperback)".
            string value = subfield.Value.Split(' ', 2)[0];
            if (subfield.Code == 'a' &&
                CatalogIsbnValidator.TryCanonicalize(value, out string canonical))
            {
                return canonical;
            }
        }
        return null;
    }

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

    [GeneratedRegex(@"^(\d{1,4})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex EditionNumberRegex();

    [GeneratedRegex(@"^aut\b|\bauthor|\byazar", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorRoleRegex();

    [GeneratedRegex(@"\btrl\b|translat|[çÇ]ev", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TranslatorRoleRegex();
}
