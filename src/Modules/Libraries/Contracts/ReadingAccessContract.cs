namespace Legivum.Modules.Libraries.Contracts;

public sealed record LibraryReadingAccessQuery(
    Guid AccountId,
    Guid LibraryId,
    Guid CatalogEntryId,
    Guid? CopyId);

public interface ILibraryReadingAccessReader
{
    Task<bool> CanAccessAsync(
        LibraryReadingAccessQuery query,
        CancellationToken cancellationToken);
}

// A reading belongs to an account and a work; the locator answers which copy
// that account can open for it. Only copies in libraries the account is a
// member of are returned.
public sealed record ReadingBookCandidate(Guid WorkId, Guid? CopyId);

public sealed record ReadingBookLocation(
    Guid LibraryId,
    Guid CopyId,
    Guid CatalogEntryId);

public interface ILibraryReadingBookLocator
{
    // Keyed by work. The candidate's own copy wins while it is still
    // accessible; otherwise the newest active, then archived, copy of the work.
    Task<IReadOnlyDictionary<Guid, ReadingBookLocation>> LocateAsync(
        Guid accountId,
        IReadOnlyCollection<ReadingBookCandidate> candidates,
        CancellationToken cancellationToken);
}
