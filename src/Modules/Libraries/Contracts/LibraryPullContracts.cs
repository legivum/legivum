namespace Legivum.Modules.Libraries.Contracts;

public enum LibraryPullPhase { Baseline, Changes }

public sealed record LibraryPullPosition(
    LibraryPullPhase Phase,
    Guid Incarnation,
    long AfterVersion,
    long TargetVersion,
    Guid? AfterLibraryId = null);

public sealed record LibraryPullQuery(Guid AccountId, int Limit, LibraryPullPosition? Position = null);

public sealed record LibraryPullItem(Guid LibraryId, long Version, LibraryListItemResponse? Library);

public sealed record LibraryPullPage(
    bool IsStale,
    LibraryPullPhase Phase,
    IReadOnlyList<LibraryPullItem> Items,
    LibraryPullPosition? NextPosition,
    bool HasMore,
    bool IsCaughtUp);

public interface ILibraryPullReader
{
    Task<LibraryPullPage> ReadAsync(LibraryPullQuery query, CancellationToken cancellationToken);
}
