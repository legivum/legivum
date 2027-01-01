namespace Legivum.Modules.Libraries.Contracts;

// A book as the copying of a phone's library left it. The cover has revision 0
// when nothing was ever said about it.
public sealed record CopiedLibraryBook(
    Guid CopyId,
    long CopyRevision,
    long DetailsRevision,
    long CoverRevision);

public enum CopiedLibraryAccess
{
    Allowed,
    NotFound,
    // A member who does not own the library.
    Forbidden,
    // The library was not made by copying a phone.
    NotCopied,
}

// A book that is in the library now.
public sealed record HeldCopiedBook(
    CopiedLibraryBook Book,
    Guid CatalogEntryId,
    Guid EditionId,
    Guid WorkId,
    string Title,
    int PhotoCount,
    // Null for a book the copying did not name.
    AddedBookUse? Use);

public enum CopiedLibraryStay
{
    Books,
    Places,
    Categories,
    Members,
    Invitations,
}

// What becomes of the library once the given books are gone.
public sealed record CopiedLibraryRest(
    IReadOnlyList<Guid> PlaceIds,
    // Why the library stays; null when it goes as well.
    CopiedLibraryStay? Stay);

/// <summary>
/// Takes back a library that was made by copying a phone. The caller owns the
/// transaction.
/// </summary>
public interface ICopiedLibraryRemover
{
    Task<CopiedLibraryAccess> AuthorizeAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken);

    // Until the transaction ends nobody can add anything to the library or
    // change its members. Waits a few seconds at most.
    Task LockAsync(Guid libraryId, CancellationToken cancellationToken);

    // Every book of the library, the oldest first.
    Task<IReadOnlyList<HeldCopiedBook>> InspectAsync(
        Guid libraryId,
        IReadOnlyCollection<CopiedLibraryBook> books,
        CancellationToken cancellationToken);

    Task<CopiedLibraryRest> FindRestAsync(
        Guid libraryId,
        IReadOnlyCollection<Guid> copiedPlaceIds,
        IReadOnlyCollection<Guid> removedCopyIds,
        CancellationToken cancellationToken);

    // False when something is no longer as it was. The caller must then roll
    // back.
    Task<bool> RemoveAsync(
        Guid libraryId,
        IReadOnlyCollection<HeldCopiedBook> books,
        CopiedLibraryRest rest,
        CancellationToken cancellationToken);
}

public sealed record HeldBookCover(Guid CatalogEntryId, long Revision, int PhotoCount);

/// <summary>Owned by Media: removes the looks of books that go for good.</summary>
public interface ILibraryBookCoverRemover
{
    // Keeps a backup and the cleaning of files away until the transaction ends.
    Task LockAsync(CancellationToken cancellationToken);

    // Only books about whose look something was ever said.
    Task<IReadOnlyList<HeldBookCover>> ReadAsync(
        Guid libraryId,
        CancellationToken cancellationToken);

    Task<bool> RemoveAsync(
        Guid libraryId,
        IReadOnlyCollection<HeldBookCover> covers,
        CancellationToken cancellationToken);
}

internal sealed class NoLibraryBookCoverRemover : ILibraryBookCoverRemover
{
    public Task LockAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<HeldBookCover>> ReadAsync(
        Guid libraryId,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<HeldBookCover>>([]);

    public Task<bool> RemoveAsync(
        Guid libraryId,
        IReadOnlyCollection<HeldBookCover> covers,
        CancellationToken cancellationToken) =>
        Task.FromResult(covers.Count == 0);
}
