using System.Globalization;
using System.Text.RegularExpressions;
using Legivum.Modules.Intake.Features;

namespace Legivum.Modules.Intake.Infrastructure;

// The series and the size a MARC record gives, whichever catalogue it is from.
internal static partial class MarcSeries
{
    // As printed, as filed, and the field older records still use.
    internal static readonly string[] Tags = ["490", "830", "440"];

    // Words that tell a publisher's name from a series named after it.
    private static readonly HashSet<string> PublisherWords = new(StringComparer.Ordinal)
    {
        "yayin", "yayini", "yayinlari", "yayinevi", "yayincilik", "yay", "kitabevi", "kitap",
        "kitaplari", "kitapevi", "basim", "basimevi", "a", "s", "ltd", "sti", "ve", "publishing",
        "publishers", "publications", "press", "books", "the",
    };

    /// <summary>
    /// The first series that is more than the publisher's name. Turkish records
    /// often put "Can Yayınları ; 2203" there: a number for every book the
    /// house ever printed.
    /// </summary>
    internal static (string? Title, string? Number) Read(
        IEnumerable<(string? Title, string? Number)> fields,
        string? publisher)
    {
        foreach ((string? rawTitle, string? rawNumber) in fields)
        {
            string title = Tidy(rawTitle);
            string number = Tidy(rawNumber);
            int divider = title.LastIndexOf(';');
            if (number.Length == 0 && divider > 0)
            {
                number = Tidy(title[(divider + 1)..]);
                title = Tidy(title[..divider]);
            }
            if (title.Length is 0 or > 300 || title.Any(char.IsControl) || IsPublisher(title, publisher))
            {
                continue;
            }
            number = NumberLabelRegex().Replace(number, string.Empty).Trim();
            return (title, number.Length is 0 or > 40 || number.Any(char.IsControl) ? null : number);
        }
        return (null, null);
    }

    /// <summary>
    /// "21 cm", "19,5 cm." or "13 x 20 cm". Libraries disagree on which side
    /// comes first; books are nearly always taller than wide.
    /// </summary>
    internal static int? HeightMillimetres(string? size)
    {
        Match match = SizeRegex().Match(size ?? string.Empty);
        if (!match.Success)
        {
            return null;
        }
        decimal height = match.Groups[1].Captures.Concat(match.Groups[2].Captures)
            .Select(side => decimal.Parse(side.Value.Replace(',', '.'), CultureInfo.InvariantCulture))
            .Max() * 10;
        // Smaller or larger is a slip of the cataloguer.
        return height is >= 50 and <= 1_000 ? (int)height : null;
    }

    private static bool IsPublisher(string title, string? publisher)
    {
        string[] own = Words(title);
        return own.Length == 0 || own.All(Words(publisher ?? string.Empty).Contains);
    }

    private static string[] Words(string text) =>
        [.. BookText.Words(text).Select(BookText.Fold).Where(word => !PublisherWords.Contains(word))];

    // Older records put the whole statement into brackets.
    private static string Tidy(string? value)
    {
        string text = (value ?? string.Empty).Trim();
        if (text.StartsWith('(') && !text[1..].Contains('('))
        {
            text = text[1..].Replace(")", string.Empty, StringComparison.Ordinal);
        }
        return text.Trim().TrimEnd('/', ':', ';', ',', '=', '.').TrimEnd();
    }

    [GeneratedRegex(@"^(?:no|nu|nr|sayı|sayi|vol|v|c|cilt|kitap|dizi no)\b\s*[.:]*\s*(?=\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumberLabelRegex();

    [GeneratedRegex(@"(?<![\d.,])(?:(\d{1,3}(?:[.,]\d)?)\s*(?:cm\s*)?[x×*-]\s*)?(\d{1,3}(?:[.,]\d)?)\s*cm\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SizeRegex();
}
