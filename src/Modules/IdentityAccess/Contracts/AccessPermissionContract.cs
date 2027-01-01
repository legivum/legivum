namespace Legivum.Modules.IdentityAccess.Contracts;

// What a program that is not the account's own app may be allowed to do. This
// is the only list: access keys and signed-in assistants use it, and whatever
// gets access later uses it too. The names are a versioned public contract: a
// stored name is never given a wider meaning, and a new ability gets a new name
// that has to be granted separately.
public static class AccessPermissions
{
    public const string BooksRead = "books:read";

    // The publication details of a book, and whether a copy is archived.
    public const string BooksWrite = "books:write";

    public const string CategoriesRead = "categories:read";
    public const string CategoriesWrite = "categories:write";

    public const string LocationsRead = "locations:read";

    // Where a copy stands; not the places themselves.
    public const string LocationsWrite = "locations:write";

    // Readings with their progress, sessions and the account's own ratings.
    public const string ReadingRead = "reading:read";

    // Readings, their progress and the ratings; not the timer.
    public const string ReadingWrite = "reading:write";

    // The timer alone, so that a small device can have it without the rest:
    // starting, stopping, and handing in a session it timed while offline.
    public const string SessionsWrite = "sessions:write";

    // The account's list of books to read, and nothing beside it.
    public const string ListsRead = "lists:read";
    public const string ListsWrite = "lists:write";

    public const string GoalsRead = "goals:read";
    public const string GoalsWrite = "goals:write";

    // What the account wrote about a copy, a session or an entry of the list.
    public const string NotesRead = "notes:read";

    // Quotes and thoughts kept while reading. They came later than notes:read,
    // which therefore does not open them.
    public const string ReadingNotesRead = "reading-notes:read";
    public const string ReadingNotesWrite = "reading-notes:write";

    // The areas a person chooses from: off, see, or change. An area without a
    // change permission can only be seen, and one without a see permission is
    // seen with the area it needs.
    public static IReadOnlyList<PermissionArea> Areas { get; } =
    [
        new("books", [BooksRead], [BooksWrite], IsSensitive: false, Needs: null),
        new("categories", [CategoriesRead], [CategoriesWrite], IsSensitive: false, Needs: "books"),
        new("places", [LocationsRead], [LocationsWrite], IsSensitive: true, Needs: "books"),
        new("readings", [ReadingRead], [ReadingWrite], IsSensitive: false, Needs: null),
        new("timer", [], [SessionsWrite], IsSensitive: false, Needs: "readings"),
        new("to-read", [ListsRead], [ListsWrite], IsSensitive: false, Needs: null),
        new("goal", [GoalsRead], [GoalsWrite], IsSensitive: false, Needs: null),
        new("notes", [NotesRead, ReadingNotesRead], [ReadingNotesWrite], IsSensitive: true, Needs: null),
    ];

    public static IReadOnlyList<string> All { get; } =
        [.. Areas.SelectMany(area => area.See.Concat(area.Change))];

    // These open something alone; a place, a category or the note of a copy is
    // always part of something else.
    private static readonly string[] Standalone =
        [BooksRead, ReadingRead, ListsRead, GoalsRead, ReadingNotesRead];

    // What cannot be used, or not be checked, without the other.
    private static readonly (string Permission, string Needs)[] Requirements =
    [
        (BooksWrite, BooksRead),
        (LocationsWrite, LocationsRead),
        (LocationsWrite, BooksRead),
        (ReadingWrite, ReadingRead),
        (SessionsWrite, ReadingRead),
        (GoalsWrite, GoalsRead),
        (ReadingNotesWrite, ReadingNotesRead),
        (ListsWrite, ListsRead),
        (CategoriesRead, BooksRead),
        (CategoriesWrite, CategoriesRead),
    ];

    public static bool IsSensitive(string permission) =>
        Areas.Any(area => area.IsSensitive && area.See.Concat(area.Change).Contains(permission));

    // Accepts known names only, and puts them in catalogue order.
    public static bool TryNormalize(
        IReadOnlyCollection<string>? requested,
        out IReadOnlyList<string> permissions)
    {
        permissions = [];
        if (requested is null ||
            requested.Count is 0 ||
            requested.Count > All.Count ||
            requested.Any(name => !All.Contains(name, StringComparer.Ordinal)))
        {
            return false;
        }

        string[] known = [.. All.Where(name => requested.Contains(name, StringComparer.Ordinal))];
        permissions = known;
        return Standalone.Any(name => known.Contains(name, StringComparer.Ordinal)) &&
            Requirements.All(rule =>
                !known.Contains(rule.Permission, StringComparer.Ordinal) ||
                known.Contains(rule.Needs, StringComparer.Ordinal));
    }

    // The areas as far as these permissions reach, for a caller that asked for
    // some of them only.
    public static IReadOnlyList<PermissionArea> Offer(IReadOnlyCollection<string> requested)
    {
        ArgumentNullException.ThrowIfNull(requested);
        PermissionArea[] asked =
        [
            .. Areas
                .Select(area => area with
                {
                    See = [.. area.See.Where(requested.Contains)],
                    Change = [.. area.Change.Where(requested.Contains)],
                })
                .Where(area => area.See.Count > 0 ||
                    (area.Change.Count > 0 && Areas.Single(known => known.Name == area.Name).See.Count == 0)),
        ];
        return [.. asked.Where(area => area.Needs is null || asked.Any(other => other.Name == area.Needs))];
    }
}

public sealed record PermissionArea(
    string Name,
    // Empty for an area that is seen with the one it needs.
    IReadOnlyList<string> See,
    // Empty while this area can only be seen. Changing includes seeing.
    IReadOnlyList<string> Change,
    // Tells more about the reader's home and thoughts than about books.
    bool IsSensitive,
    // The area without which this one opens nothing.
    string? Needs);
