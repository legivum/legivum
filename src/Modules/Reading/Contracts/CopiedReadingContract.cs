using Legivum.BuildingBlocks.Persistence;

namespace Legivum.Modules.Reading.Contracts;

// What the copying of a phone recorded about one work, as it left it.
public sealed record CopiedReadingParts(
    Guid WorkId,
    long? RatingRevision,
    IReadOnlyCollection<RecordRevision> Attempts,
    IReadOnlyCollection<RecordRevision> Sessions,
    IReadOnlyCollection<RecordRevision> Notes);

// What the account has recorded about the work now.
public sealed record HeldReadingParts(
    AddedReadingUse Use,
    IReadOnlyList<Guid> ReadingIds,
    IReadOnlyList<RecordRevision> Attempts,
    IReadOnlyList<RecordRevision> Sessions,
    IReadOnlyList<RecordRevision> Ratings,
    IReadOnlyList<RecordRevision> Notes);

/// <summary>
/// Takes back what the copying of a phone recorded about books that go for good.
/// The caller owns the transaction.
/// </summary>
public interface ICopiedReadingRemover
{
    // By work; each work is asked for once.
    Task<IReadOnlyDictionary<Guid, HeldReadingParts>> InspectAsync(
        Guid accountId,
        IReadOnlyCollection<CopiedReadingParts> works,
        CancellationToken cancellationToken);

    // False when one of them is no longer as it was. The caller must then roll
    // back.
    Task<bool> RemoveAsync(
        Guid accountId,
        IReadOnlyCollection<HeldReadingParts> parts,
        CancellationToken cancellationToken);
}
