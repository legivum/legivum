using Legivum.BuildingBlocks.Persistence;

namespace Legivum.Modules.Planning.Contracts;

// The entry that the copying of a phone put on the list for a work, if any.
public sealed record CopiedToRead(Guid WorkId, RecordRevision? Entry);

public enum CopiedToReadUse
{
    Unchanged,
    // The account put the work on its list itself, or changed the entry.
    Changed,
    // The work is on the list of somebody else.
    InUse,
}

public sealed record HeldToRead(
    CopiedToReadUse Use,
    // Null when the entry is not there any more.
    Guid? EntryId,
    bool IsListed);

/// <summary>
/// Says how a copied book stands on lists of books to read.
/// <see cref="IToReadImportUndo"/> locks the list and removes entries.
/// </summary>
public interface ICopiedToReadReader
{
    // By work; each work is asked for once.
    Task<IReadOnlyDictionary<Guid, HeldToRead>> InspectAsync(
        Guid accountId,
        IReadOnlyCollection<CopiedToRead> works,
        CancellationToken cancellationToken);
}
