namespace Legivum.Modules.Planning.Contracts;

// A book of another list. With a work it is one the account's libraries hold;
// otherwise it is known by its title and author only. The key names the entry
// in the list it comes from.
public sealed record ToReadImport(
    string Key,
    string Title,
    IReadOnlyList<string> Authors,
    string? Note,
    Guid? WorkId);

/// <summary>
/// Puts books of another list on the account's list of books to read. The
/// caller owns the transaction and SaveChanges.
/// </summary>
public interface IToReadImporter
{
    bool IsValid(ToReadImport book);

    // The keys of the books that are not on the list yet.
    Task<IReadOnlySet<string>> FindMissingAsync(
        Guid accountId,
        IReadOnlyCollection<ToReadImport> books,
        CancellationToken cancellationToken);

    // Adds the missing ones at the end, in the given order, and returns the
    // entries they became, by key.
    Task<IReadOnlyDictionary<string, Guid>> StageAsync(
        Guid accountId,
        IReadOnlyList<ToReadImport> books,
        CancellationToken cancellationToken);
}
