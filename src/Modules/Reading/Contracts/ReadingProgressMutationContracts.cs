namespace Legivum.Modules.Reading.Contracts;

/// <summary>
/// Narrow cross-module port for staging one owned reading-progress mutation in
/// the caller's current persistence transaction. The caller owns SaveChanges
/// so its own durable record can commit atomically with the Reading mutation.
/// </summary>
public interface IReadingProgressMutationPort
{
    Task<bool> IsOwnedAsync(
        Guid accountId,
        Guid attemptId,
        CancellationToken cancellationToken);

    Task<ReadingProgressMutationResult> StageAsync(
        Guid accountId,
        Guid attemptId,
        AppendReadingProgressRequest request,
        CancellationToken cancellationToken);
}

public sealed record ReadingProgressMutationResult(
    ReadingProgressMutationStatus Status,
    long? ResultingRevision = null);

public enum ReadingProgressMutationStatus
{
    Staged,
    Invalid,
    NotFound,
    RevisionConflict,
    StateConflict,
}
