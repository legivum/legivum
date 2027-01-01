namespace Legivum.Modules.Libraries.Contracts;

// A book as ILibraryBookImporter added it.
public sealed record AddedLibraryBook(
    Guid WorkId,
    Guid EditionId,
    Guid CatalogEntryId,
    Guid CopyId,
    IReadOnlyCollection<Guid> CategoryIds);

public enum AddedBookUse
{
    Unchanged,
    Details,
    // The copy was changed, moved, archived or restored, or there is another.
    Copy,
    Cover,
    Categories,
    // Something outside this library builds on it.
    InUse,
}

/// <summary>
/// Takes back books that an import added and nobody has changed or used since.
/// The caller owns the transaction and has authorized the account.
/// </summary>
public interface ILibraryBookImportUndo
{
    // The locks of an import and of the library's categories.
    Task LockAsync(Guid libraryId, CancellationToken cancellationToken);

    // By copy.
    Task<IReadOnlyDictionary<Guid, AddedBookUse>> InspectAsync(
        Guid libraryId,
        IReadOnlyCollection<AddedLibraryBook> books,
        CancellationToken cancellationToken);

    // Which of these categories nobody changed and no other book needs, once the
    // given books are gone.
    Task<IReadOnlyList<Guid>> FindUnusedCategoriesAsync(
        Guid libraryId,
        IReadOnlyCollection<Guid> categoryIds,
        IReadOnlyCollection<Guid> removedCatalogEntryIds,
        CancellationToken cancellationToken);

    // False when one of them is no longer as it was. The caller must then roll
    // back.
    Task<bool> RemoveAsync(
        Guid libraryId,
        IReadOnlyCollection<AddedLibraryBook> books,
        IReadOnlyCollection<Guid> categoryIds,
        CancellationToken cancellationToken);
}

/// <summary>Owned by Media: the books whose look somebody has touched.</summary>
public interface ILibraryBookCoverUse
{
    Task<IReadOnlySet<Guid>> FindTouchedAsync(
        Guid libraryId,
        IReadOnlyCollection<Guid> catalogEntryIds,
        CancellationToken cancellationToken);
}

internal sealed class NoLibraryBookCovers : ILibraryBookCoverUse
{
    public Task<IReadOnlySet<Guid>> FindTouchedAsync(
        Guid libraryId,
        IReadOnlyCollection<Guid> catalogEntryIds,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());
}
