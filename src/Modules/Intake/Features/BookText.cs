using System.Globalization;
using System.Text;

namespace Legivum.Modules.Intake.Features;

// Turns text a reader typed, or a phone read off a cover, into words that can
// be compared: letters without accents, so "Kürk", "KURK" and "kurk" agree.
internal static class BookText
{
    internal const int MaximumInputLength = 400;
    internal const int MaximumWords = 14;
    private const int MaximumComparedWords = 80;

    // Printed on many covers, so useless for finding one book. They still count
    // when comparing: "Kitap Hırsızı" and "The Road" are titles.
    private static readonly HashSet<string> Noise = new(StringComparer.Ordinal)
    {
        "yayinlari", "yayinevi", "yayincilik", "yayin", "yayinlar", "kitabevi", "kitap", "kitaplari",
        "baski", "basim", "roman", "oyku", "siir", "ceviren", "ceviri", "cev", "yazar", "yazan",
        "turkcesi", "edition", "novel", "bestseller", "translated", "isbn", "dizisi", "klasikleri",
        "the", "and", "ve", "bir", "ile", "by", "of",
    };

    internal static IReadOnlyList<string> SearchWords(string text)
    {
        IReadOnlyList<string> words = Words(text);
        string[] telling = [.. words.Where(word => word.Length > 1 &&
            !Noise.Contains(Fold(word)) &&
            (word.Length > 2 || !word.All(char.IsAsciiDigit)))];
        // A title made only of common words still has to be searched.
        return [.. (telling.Length == 0 ? words : telling)
            .DistinctBy(Fold, StringComparer.Ordinal)
            .Take(MaximumWords)];
    }

    internal static IReadOnlyList<string> ComparedWords(string text) =>
        [.. Words(text).Select(Fold).Distinct(StringComparer.Ordinal).Take(MaximumComparedWords)];

    // Text from outside may hold code points that have no meaning in any text,
    // which the framework refuses to normalize.
    internal static string Normalize(string text, NormalizationForm form = NormalizationForm.FormC)
    {
        var valid = new StringBuilder(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            if ((rune.Value & 0xfffe) != 0xfffe && rune.Value is not (>= 0xfdd0 and <= 0xfdef))
            {
                valid.Append(rune.ToString());
            }
        }
        return valid.ToString().Normalize(form);
    }

    internal static IReadOnlyList<string> Words(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (Rune rune in Normalize(text).EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune))
            {
                word.Append(rune.ToString());
                continue;
            }
            Flush(words, word);
        }
        Flush(words, word);
        return words;
    }

    internal static string Fold(string word)
    {
        var folded = new StringBuilder(word.Length);
        foreach (char character in Normalize(word, NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                folded.Append(character is 'ı' or 'İ' ? 'i' : char.ToLowerInvariant(character));
            }
        }
        return folded.ToString();
    }

    // How much of `candidate` the given words account for, from 0 to 1,
    // forgiving the letters a camera commonly misreads.
    internal static double Coverage(IReadOnlyList<string> foldedInput, string candidate)
    {
        string[] words = [.. Words(candidate).Select(Fold)];
        if (words.Length == 0)
        {
            return 0;
        }
        double matched = words.Sum(word => foldedInput.Any(input => Similar(input, word)) ? word.Length : 0);
        return matched / words.Sum(word => word.Length);
    }

    internal static bool Similar(string left, string right)
    {
        if (left == right)
        {
            return true;
        }
        int shorter = Math.Min(left.Length, right.Length);
        int allowed = shorter >= 9 ? 2 : shorter >= 4 ? 1 : 0;
        return allowed > 0 &&
            Math.Abs(left.Length - right.Length) <= allowed &&
            Distance(left, right) <= allowed;
    }

    private static int Distance(string left, string right)
    {
        int[] previous = [.. Enumerable.Range(0, right.Length + 1)];
        int[] current = new int[right.Length + 1];
        for (int row = 1; row <= left.Length; row++)
        {
            current[0] = row;
            for (int column = 1; column <= right.Length; column++)
            {
                current[column] = Math.Min(
                    Math.Min(current[column - 1], previous[column]) + 1,
                    previous[column - 1] + (left[row - 1] == right[column - 1] ? 0 : 1));
            }
            (previous, current) = (current, previous);
        }
        return previous[right.Length];
    }

    private static void Flush(List<string> words, StringBuilder word)
    {
        if (word.Length > 0)
        {
            words.Add(word.ToString());
        }
        word.Clear();
    }
}
