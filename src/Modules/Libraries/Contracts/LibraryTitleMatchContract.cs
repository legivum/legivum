namespace Legivum.Modules.Libraries.Contracts;

// A book known only by the title and author somebody typed. Works already ruled
// out for it are not returned again.
public sealed record LibraryTitleQuery(
    Guid Key,
    string Title,
    string? Author,
    IReadOnlyCollection<Guid> DeclinedWorkIds);

public sealed record LibraryTitleMatch(
    Guid WorkId,
    Guid LibraryId,
    string LibraryName,
    Guid CopyId,
    Guid CatalogEntryId,
    string Title,
    IReadOnlyList<string> Authors);

public interface ILibraryTitleMatchReader
{
    // Keyed by query: at most one book with the same title, case and accents
    // aside, among the active copies in the account's libraries. A book whose
    // author matches too comes first. It is a suggestion, never proof that the
    // two are the same book.
    Task<IReadOnlyDictionary<Guid, LibraryTitleMatch>> MatchAsync(
        Guid accountId,
        IReadOnlyCollection<LibraryTitleQuery> queries,
        IReadOnlyCollection<Guid> skippedWorkIds,
        CancellationToken cancellationToken);
}
