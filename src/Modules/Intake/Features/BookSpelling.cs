using Legivum.Modules.Intake.Contracts;

namespace Legivum.Modules.Intake.Features;

// Many records of Turkish books lost their letters on the way: "Toplum
// Sozlesmesi", "Is Bankasi". When another record has the same words with their
// accents, they are put back. Words are never changed otherwise, and nothing is
// guessed without such a record.
internal static class BookSpelling
{
    private const string TurkishLetters = "ığşİĞŞ";

    /// <summary>Gives the books found together the best spelling any of them has.</summary>
    internal static IntakeBookCandidate[] Share(IReadOnlyList<IntakeBookCandidate> books)
    {
        // Names mean the same in every record.
        string[] names = [.. books
            .SelectMany(book => book.Authors.Concat(book.Translators).Append(book.Publisher))
            .OfType<string>()
            .Where(HasAccents)
            .Distinct(StringComparer.Ordinal)];
        return [.. books.Select(book => book with
        {
            Title = books
                .Where(other => IsSameBook(book, other))
                .Aggregate(book.Title, (title, other) => FillAccents(title, other.Title)),
            Subtitle = book.Subtitle is null
                ? null
                : books
                    .Where(other => IsSameBook(book, other))
                    .Aggregate(book.Subtitle, (subtitle, other) => FillAccents(subtitle, other.Subtitle)),
            Publisher = book.Publisher is null ? null : FillFrom(names, book.Publisher),
            Authors = [.. book.Authors.Select(name => FillFrom(names, name))],
            Translators = [.. book.Translators.Select(name => FillFrom(names, name))],
        })];
    }

    /// <summary>Takes accents from another record of the same ISBN.</summary>
    internal static IsbnMetadataProviderCandidate Fill(
        IsbnMetadataProviderCandidate book,
        IsbnMetadataProviderCandidate other)
    {
        string[] names = [.. other.Authors.Concat(other.Translators).Append(other.Publisher).OfType<string>()];
        return book with
        {
            Title = FillAccents(book.Title, other.Title),
            Subtitle = book.Subtitle is null ? null : FillAccents(book.Subtitle, other.Subtitle),
            Publisher = book.Publisher is null ? null : FillFrom(names, book.Publisher),
            Authors = [.. book.Authors.Select(name => FillFrom(names, name))],
            Translators = [.. book.Translators.Select(name => FillFrom(names, name))],
        };
    }

    /// <summary>A book published in Turkey whose record has none of its letters.</summary>
    internal static bool MayHaveLostLetters(IsbnMetadataProviderCandidate book) =>
        (book.Isbn.StartsWith("978975", StringComparison.Ordinal) ||
         book.Isbn.StartsWith("978605", StringComparison.Ordinal) ||
         book.Isbn.StartsWith("978625", StringComparison.Ordinal) ||
         book.Isbn.StartsWith("9789944", StringComparison.Ordinal)) &&
        !HasAccents(string.Join(' ', [book.Title, book.Subtitle, book.Publisher, .. book.Authors, .. book.Translators]));

    /// <summary>
    /// <paramref name="text"/> with the accents of <paramref name="better"/> when
    /// both are the same words. Capitals and punctuation stay as they are.
    /// </summary>
    internal static string FillAccents(string text, string? better)
    {
        // The record with fewer accents is the damaged one, also where it has an
        // accent the other lacks: a wrong "ı" is a common damage.
        if (better is null || CountAccents(better) <= CountAccents(text) ||
            BookText.Normalize(text) is not { } own ||
            BookText.Normalize(better) is not { } other)
        {
            return text;
        }
        int[] ownLetters = [.. Enumerable.Range(0, own.Length).Where(index => char.IsLetterOrDigit(own[index]))];
        char[] otherLetters = [.. other.Where(char.IsLetterOrDigit)];
        if (ownLetters.Length != otherLetters.Length ||
            !BookText.Words(own).Select(BookText.Fold)
                .SequenceEqual(BookText.Words(other).Select(BookText.Fold), StringComparer.Ordinal))
        {
            return text;
        }

        bool turkish = other.Any(TurkishLetters.Contains);
        char[] filled = own.ToCharArray();
        for (int index = 0; index < otherLetters.Length; index++)
        {
            char mine = own[ownLetters[index]];
            char theirs = otherLetters[index];
            if (!char.IsAscii(mine))
            {
                continue;
            }
            if (!char.IsAscii(theirs))
            {
                filled[ownLetters[index]] = char.IsUpper(mine) ? Upper(theirs) : Lower(theirs);
            }
            // A capital of the dotted "i" that lost its dot.
            else if (turkish && mine == 'I' && theirs == 'i')
            {
                filled[ownLetters[index]] = 'İ';
            }
        }
        return new string(filled);
    }

    private static string FillFrom(IEnumerable<string> names, string name) =>
        names.Aggregate(name, FillAccents);

    // The same number, or the same words by an author of the same surname:
    // "Kar" and "Kâr" are different books.
    private static bool IsSameBook(IntakeBookCandidate left, IntakeBookCandidate right) =>
        left.Isbn is not null && right.Isbn is not null &&
            BookIsbn.Key(left.Isbn) == BookIsbn.Key(right.Isbn) ||
        Surname(left) is string surname && surname == Surname(right);

    private static string? Surname(IntakeBookCandidate book) =>
        book.Authors is [string author, ..] && BookText.Words(author) is [.., string surname]
            ? BookText.Fold(surname)
            : null;

    private static bool HasAccents(string text) => CountAccents(text) > 0;

    private static int CountAccents(string text) =>
        text.Count(character => !char.IsAscii(character) && char.IsLetter(character));

    // The rules of Turkish, whatever the culture of the server.
    private static char Upper(char letter) => letter switch
    {
        'ı' => 'I',
        _ => char.ToUpperInvariant(letter),
    };

    private static char Lower(char letter) => letter switch
    {
        'İ' => 'i',
        _ => char.ToLowerInvariant(letter),
    };
}
