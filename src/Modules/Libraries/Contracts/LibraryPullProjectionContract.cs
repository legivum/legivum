namespace Legivum.Modules.Libraries.Contracts;

public interface ILibraryPullProjectionReader
{
    Task<long> CaptureAnchorAsync(Guid accountId, CancellationToken cancellationToken);

    Task<long> ReadCurrentVersionAsync(Guid accountId, CancellationToken cancellationToken);

    Task<LibraryPullBaselinePage> ReadBaselineAsync(
        Guid accountId,
        long anchorVersion,
        Guid? afterLibraryId,
        int limit,
        CancellationToken cancellationToken);

    Task<LibraryPullChangePage> ReadChangesAsync(
        Guid accountId,
        long afterVersion,
        long targetVersion,
        int limit,
        CancellationToken cancellationToken);
}

public sealed record LibraryPullProjection(
    Guid LibraryId,
    string Name,
    string? Description,
    bool IsVisibleOnProfile,
    string Role,
    DateTimeOffset CreatedAt,
    DateTimeOffset JoinedAt,
    long SyncVersion);

public sealed record LibraryPullBaselinePage(
    IReadOnlyList<LibraryPullProjection> Items,
    bool HasMore,
    Guid? LastLibraryId);

public enum LibraryPullChangeKind
{
    Upserted,
    Removed,
}

public sealed record LibraryPullChange(
    Guid LibraryId,
    long Version,
    LibraryPullChangeKind Kind,
    DateTimeOffset OccurredAt,
    DateTimeOffset? RemovedExpiresAt,
    LibraryPullProjection? Projection);

public sealed record LibraryPullChangePage(
    IReadOnlyList<LibraryPullChange> Items,
    bool HasMore,
    long? LastVersion);
