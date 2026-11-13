using System.Globalization;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Sync.Contracts;

namespace Legivum.Modules.Sync.Features;

internal sealed class LibraryPullService(
    ILibraryPullReader reader, LibraryPullCursorCodec cursors, LibrarySyncPolicy policy, TimeProvider clock)
{
    internal async Task<LibraryPullResult> ReadAsync(
        Guid account, int limit, string? cursor, CancellationToken cancellationToken)
    {
        LibraryPullToken? token = null;
        if (cursor is not null)
        {
            LibraryPullCursorStatus decoded = cursors.Decode(account, cursor, out token);
            if (decoded != LibraryPullCursorStatus.Valid) return new LibraryPullResult(decoded);
        }
        DateTimeOffset started = token?.StartedAt ?? clock.GetUtcNow();
        LibraryPullPage page = await reader.ReadAsync(new LibraryPullQuery(account, limit, token?.Position), cancellationToken);
        if (page.IsStale) return new LibraryPullResult(LibraryPullCursorStatus.Stale);
        DateTimeOffset now = clock.GetUtcNow();
        string next = cursors.Encode(new LibraryPullToken(account,
            page.NextPosition ?? throw new InvalidOperationException("The library pull position is unavailable."),
            page.IsCaughtUp ? now : started));
        LibraryPullItemResponse[] items = [.. page.Items.Select(item => new LibraryPullItemResponse(
            item.LibraryId, item.Version.ToString(CultureInfo.InvariantCulture),
            item.Library is null ? "Removed" : "Upserted", item.Library))];
        return new LibraryPullResult(LibraryPullCursorStatus.Valid, new LibraryPullResponse(
            page.Phase.ToString(), items, next, page.HasMore,
            page.IsCaughtUp ? now.AddDays(policy.AccessLeaseDays) : null));
    }
}

internal sealed record LibraryPullResult(LibraryPullCursorStatus Status, LibraryPullResponse? Response = null);
