using Legivum.BuildingBlocks.Persistence;

namespace Legivum.Modules.Planning.Features.ToRead;

/// <summary>A typed title and author, as the search compares them.</summary>
internal sealed record WantedBookKey
{
    internal WantedBookKey(string title, string? author) =>
        (Title, Author) = (Key(title), Key(author));

    internal string Title { get; }
    internal string Author { get; }

    /// <summary>The same title, unless two named authors differ.</summary>
    internal bool IsSameAs(WantedBookKey other) =>
        Title == other.Title &&
        (Author.Length == 0 ||
         other.Author.Length == 0 ||
         Author.Contains(other.Author, StringComparison.Ordinal) ||
         other.Author.Contains(Author, StringComparison.Ordinal));

    private static string Key(string? text) => string.Join(
        ' ',
        SearchKey.Fold(text ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
