namespace Legivum.Modules.Reading.Contracts;

// What IReadingImporter added to one work.
public sealed record AddedReadingParts(
    Guid WorkId,
    // The work came with the import and is to go as well, so nothing else may
    // refer to it.
    bool WorkGoes,
    IReadOnlyCollection<Guid> ReadingIds,
    IReadOnlyCollection<Guid> RatingIds,
    IReadOnlyCollection<Guid> NoteIds);

public enum AddedReadingUse
{
    Unchanged,
    // The account changed what was added, or recorded more about the work.
    Changed,
    // Another account recorded something about the work.
    InUse,
}

// Names only what is still there.
public sealed record PresentReadingParts(
    AddedReadingUse Use,
    IReadOnlyList<Guid> ReadingIds,
    IReadOnlyList<Guid> AttemptIds,
    IReadOnlyList<Guid> RatingIds,
    IReadOnlyList<Guid> NoteIds);

/// <summary>
/// Takes back readings, ratings and notes that an import added and nobody has
/// changed or used since. The caller owns the transaction.
/// </summary>
public interface IReadingImportUndo
{
    // By work; each work is asked for once.
    Task<IReadOnlyDictionary<Guid, PresentReadingParts>> InspectAsync(
        Guid accountId,
        IReadOnlyCollection<AddedReadingParts> works,
        CancellationToken cancellationToken);

    // False when one of them is no longer as it was. The caller must then roll
    // back.
    Task<bool> RemoveAsync(
        Guid accountId,
        IReadOnlyCollection<PresentReadingParts> parts,
        CancellationToken cancellationToken);
}
