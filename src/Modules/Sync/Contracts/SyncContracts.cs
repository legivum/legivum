namespace Legivum.Modules.Sync.Contracts;

/// <summary>
/// One typed reading-progress operation. The operation identifier is carried by
/// the route, so the body holds only the mutation input the server needs to
/// re-validate ownership, revision and progress.
/// </summary>
public sealed record ApplyReadingProgressOperationRequest(
    Guid ReadingAttemptId,
    long ExpectedRevision,
    string Unit,
    decimal Value,
    DateTimeOffset? ObservedAt = null);

public sealed record ApplyReadingProgressOperationResponse(
    string Outcome,
    long ResultingRevision);
