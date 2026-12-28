using System.Text;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Features.Listing;

namespace Legivum.Modules.Libraries.Features.Search;

internal sealed record BookSearchQuery(
    string Value,
    string? Isbn,
    Guid? LibraryId,
    Guid? LocationId,
    BookSearchCopyState State,
    IReadOnlyList<BookSearchReadingStatus>? ReadingStatuses,
    int Limit,
    BookSearchCursor? Cursor,
    BookSearchSort Sort = BookSearchSort.Newest,
    // The folded name of a category, in whichever library it is.
    string? CategoryKey = null,
    bool WithoutCategory = false)
{
    internal const int DefaultLimit = 20;
    internal const int MaximumLimit = 50;
    internal const int MaximumQueryScalarCount = 100;

    // The words of the query, folded, the longest first: it is the most telling
    // one, so it leads the search. A word inside another one adds nothing.
    private readonly string[] words = SplitWords(Value);

    internal string Pattern => ToPattern(words.Length == 0 ? string.Empty : words[0]);

    internal string[] OtherPatterns => [.. words.Skip(1).Select(ToPattern)];

    // An empty query browses every accessible copy through the filters alone.
    internal bool IsBrowse => Value.Length == 0;

    internal static bool TryCreate(
        string? query,
        Guid? libraryId,
        Guid? locationId,
        string? state,
        string? readingStatus,
        int? limit,
        string? cursor,
        out BookSearchQuery? result,
        out BookSearchValidationError error,
        string? sort = null,
        string? category = null,
        bool withoutCategory = false)
    {
        result = null;
        error = BookSearchValidationError.Query;
        string value = query?.Trim() ?? string.Empty;
        if (value.Length != 0 &&
            (value.EnumerateRunes().Count() is < 2 or > MaximumQueryScalarCount ||
             value.IndexOfAny('\r', '\n', '\0') >= 0))
        {
            return false;
        }
        if (libraryId == Guid.Empty ||
            locationId == Guid.Empty ||
            category is not null && (withoutCategory || category.Contains('\0', StringComparison.Ordinal)))
        {
            error = BookSearchValidationError.Filter;
            return false;
        }

        BookSearchCopyState copyState;
        if (state is null || string.Equals(state, "Active", StringComparison.OrdinalIgnoreCase))
        {
            copyState = BookSearchCopyState.Active;
        }
        else if (string.Equals(state, "Archived", StringComparison.OrdinalIgnoreCase))
        {
            copyState = BookSearchCopyState.Archived;
        }
        else
        {
            error = BookSearchValidationError.Filter;
            return false;
        }

        // One status, or several separated by commas ("NotStarted,Reading").
        List<BookSearchReadingStatus>? parsedReadingStatuses = null;
        if (readingStatus is not null)
        {
            parsedReadingStatuses = [];
            foreach (string part in readingStatus.Split(','))
            {
                if (!Enum.TryParse(
                        part,
                        ignoreCase: true,
                        out BookSearchReadingStatus parsed) ||
                    !string.Equals(parsed.ToString(), part, StringComparison.OrdinalIgnoreCase) ||
                    parsedReadingStatuses.Contains(parsed))
                {
                    error = BookSearchValidationError.Filter;
                    return false;
                }
                parsedReadingStatuses.Add(parsed);
            }
        }

        BookSearchSort order;
        if (sort is null || string.Equals(sort, "newest", StringComparison.OrdinalIgnoreCase))
        {
            order = BookSearchSort.Newest;
        }
        else if (string.Equals(sort, "title", StringComparison.OrdinalIgnoreCase))
        {
            order = BookSearchSort.Title;
        }
        else
        {
            error = BookSearchValidationError.Filter;
            return false;
        }

        int pageSize = limit ?? DefaultLimit;
        if (pageSize is < 1 or > MaximumLimit)
        {
            error = BookSearchValidationError.Limit;
            return false;
        }

        BookSearchCursor? position = null;
        if (cursor is not null)
        {
            if (order == BookSearchSort.Title)
            {
                if (!TitleCursorTokenCodec.TryDecode(cursor, out string titleKey, out Guid titleCopyId))
                {
                    error = BookSearchValidationError.Cursor;
                    return false;
                }
                position = new BookSearchCursor(null, titleKey, titleCopyId);
            }
            else
            {
                if (!DescendingCursorTokenCodec.TryDecode(
                        cursor,
                        out DateTimeOffset createdAt,
                        out Guid copyId))
                {
                    error = BookSearchValidationError.Cursor;
                    return false;
                }
                position = new BookSearchCursor(createdAt, null, copyId);
            }
        }

        result = new BookSearchQuery(
            value,
            value.Length == 0 ? null : TryCanonicalizeIsbn(value),
            libraryId,
            locationId,
            copyState,
            parsedReadingStatuses,
            pageSize,
            position,
            order,
            category is null ? null : SearchKey.Fold(category.Trim()),
            withoutCategory);
        return true;
    }

    // "Kemal, Yaşar" is how catalogues write a name, so punctuation around a
    // word is dropped. A query of nothing else is searched as it is.
    private static string[] SplitWords(string value)
    {
        string folded = SearchKey.Fold(value);
        string[] parts = folded.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string[] trimmed = [.. parts.Select(TrimPunctuation).Where(word => word.Length != 0)];
        var words = new List<string>();
        foreach (string word in (trimmed.Length == 0 ? parts : trimmed)
            .OrderByDescending(word => word.Length))
        {
            if (!words.Any(longer => longer.Contains(word, StringComparison.Ordinal)))
            {
                words.Add(word);
            }
        }
        return [.. words];
    }

    private static string TrimPunctuation(string word)
    {
        int start = 0;
        int end = word.Length;
        while (start < end && char.IsPunctuation(word[start]))
        {
            start++;
        }
        while (end > start && char.IsPunctuation(word[end - 1]))
        {
            end--;
        }
        return word[start..end];
    }

    private static string ToPattern(string word) => "%" + EscapeLike(word) + "%";

    private static string? TryCanonicalizeIsbn(string value)
    {
        string canonical = value.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        return canonical.Length switch
        {
            10 when IsValidIsbn10(canonical) => canonical,
            13 when IsValidIsbn13(canonical) => canonical,
            _ => null,
        };
    }

    private static bool IsValidIsbn10(string value)
    {
        int total = 0;
        for (int index = 0; index < 10; index++)
        {
            int digit = index == 9 && value[index] == 'X'
                ? 10
                : value[index] is >= '0' and <= '9' ? value[index] - '0' : -1;
            if (digit < 0)
            {
                return false;
            }
            total += (10 - index) * digit;
        }
        return total % 11 == 0;
    }

    private static bool IsValidIsbn13(string value)
    {
        if ((!value.StartsWith("978", StringComparison.Ordinal) &&
             !value.StartsWith("979", StringComparison.Ordinal)) ||
            value.Any(character => character is < '0' or > '9'))
        {
            return false;
        }
        int total = 0;
        for (int index = 0; index < 12; index++)
        {
            total += (value[index] - '0') * (index % 2 == 0 ? 1 : 3);
        }
        return (10 - total % 10) % 10 == value[12] - '0';
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}

// Newest order resumes after (CreatedAt, CopyId); title order after
// (TitleKey, CopyId), where TitleKey is the folded search title.
internal readonly record struct BookSearchCursor(DateTimeOffset? CreatedAt, string? TitleKey, Guid CopyId);

internal enum BookSearchSort
{
    Newest,
    Title,
}

internal enum BookSearchCopyState
{
    Active,
    Archived,
}

internal enum BookSearchReadingStatus
{
    NotStarted,
    Reading,
    Paused,
    Completed,
    Abandoned,
}

internal enum BookSearchValidationError
{
    Query,
    Filter,
    Limit,
    Cursor,
}
