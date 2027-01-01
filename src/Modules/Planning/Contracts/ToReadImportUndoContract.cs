namespace Legivum.Modules.Planning.Contracts;

public sealed record AddedToRead(
    IReadOnlyCollection<Guid> EntryIds,
    // Works that are to go as well, so no other entry may refer to them.
    IReadOnlyCollection<Guid> RemovedWorkIds,
    // Readings of the same import. One that took an entry off the list is no
    // change by the reader.
    IReadOnlyCollection<Guid> AttemptIds);

public sealed record AddedToReadState(
    // Those still on the list.
    IReadOnlySet<Guid> ListedEntryIds,
    // Those the reader has changed since.
    IReadOnlySet<Guid> ChangedEntryIds,
    // Removed works that the account put on its list itself.
    IReadOnlySet<Guid> ListedWorkIds,
    // Removed works that are on the list of somebody else.
    IReadOnlySet<Guid> WorkIdsInUse);

/// <summary>
/// Takes back entries that an import put on the account's list of books to
/// read. The caller owns the transaction and SaveChanges.
/// </summary>
public interface IToReadImportUndo
{
    Task LockAsync(Guid accountId, CancellationToken cancellationToken);

    Task<AddedToReadState> InspectAsync(
        Guid accountId,
        AddedToRead added,
        CancellationToken cancellationToken);

    // Entries that left the list because of these readings and belong on it
    // again without them.
    Task<IReadOnlyList<Guid>> FindReturningAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> attemptIds,
        IReadOnlyCollection<Guid> removedEntryIds,
        CancellationToken cancellationToken);

    Task StageAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> removedEntryIds,
        IReadOnlyCollection<Guid> returningEntryIds,
        CancellationToken cancellationToken);
}
