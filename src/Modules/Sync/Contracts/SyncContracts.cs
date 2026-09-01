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

public sealed record PullLibrariesResponse(
    string Phase,
    IReadOnlyList<PulledLibraryResponse> Libraries,
    IReadOnlyList<PulledLibraryChangeResponse> Changes,
    string NextCursor,
    DateTimeOffset? OfflineAccessExpiresAtUtc);

public sealed record PulledLibraryResponse(
    Guid LibraryId,
    string Name,
    string? Description,
    bool IsVisibleOnProfile,
    string Role,
    DateTimeOffset CreatedAt,
    DateTimeOffset JoinedAt,
    long Version);

public sealed record PulledLibraryChangeResponse(
    Guid LibraryId,
    long Version,
    string Kind,
    DateTimeOffset OccurredAt,
    DateTimeOffset? RemovedExpiresAt,
    PulledLibraryResponse? Library);
