using Legivum.Modules.Planning.Contracts;

namespace Legivum.Modules.Planning.Domain;

internal static class PlanningText
{
    internal const int MaximumTitleLength = AssistantToReadLimits.Title;
    internal const int MaximumAuthorLength = AssistantToReadLimits.Author;
    internal const int MaximumNoteLength = AssistantToReadLimits.Note;

    internal static string Title(string? value) =>
        SingleLine(value, MaximumTitleLength, nameof(value)) ??
        throw new ArgumentException("Planning text is required.", nameof(value));

    internal static string? Author(string? value) =>
        SingleLine(value, MaximumAuthorLength, nameof(value));

    internal static string? Note(string? value) =>
        Canonical(
            value?.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'),
            MaximumNoteLength,
            nameof(value));

    // The authors of a known book as one line: as many whole names as fit.
    internal static string? JoinAuthors(IEnumerable<string> authors)
    {
        string? joined = null;
        foreach (string author in authors)
        {
            string next = joined is null ? author : $"{joined}, {author}";
            if (next.EnumerateRunes().Count() > MaximumAuthorLength)
            {
                break;
            }
            joined = next;
        }
        return joined;
    }

    private static string? SingleLine(string? value, int maximumLength, string parameterName) =>
        value is not null && value.AsSpan().Trim().IndexOfAny('\r', '\n') >= 0
            ? throw new ArgumentException("Planning text is invalid.", parameterName)
            : Canonical(value, maximumLength, parameterName);

    private static string? Canonical(string? value, int maximumLength, string parameterName)
    {
        string? canonical = value?.Trim();
        if (string.IsNullOrEmpty(canonical))
        {
            return null;
        }
        if (canonical.Contains('\0', StringComparison.Ordinal) ||
            canonical.EnumerateRunes().Count() > maximumLength)
        {
            throw new ArgumentException("Planning text is invalid.", parameterName);
        }
        return canonical;
    }
}
