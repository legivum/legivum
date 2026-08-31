using Legivum.Modules.Libraries.Contracts;

namespace Legivum.Modules.Sync.Features.LibraryPull;

internal sealed class LibraryPullService(
    ILibraryPullProjectionReader reader,
    LibraryPullCursorCodec cursorCodec,
    TimeProvider timeProvider)
{
    internal static readonly TimeSpan OfflineLeaseLifetime = TimeSpan.FromDays(30);

    internal async Task<LibraryPullResult> PullAsync(
        Guid accountId,
        int limit,
        string? cursorToken,
        CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || limit is < 1 or > 500)
        {
            return LibraryPullResult.Invalid;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (cursorToken is null)
        {
            long anchor = await reader.CaptureAnchorAsync(accountId, cancellationToken);
            return await ReadBaselineAsync(
                new LibraryPullBaselineCursor(accountId, anchor, null, now),
                limit,
                cancellationToken);
        }

        LibraryPullCursorDecodeResult decoded = cursorCodec.Decode(accountId, cursorToken);
        if (decoded.Status is LibraryPullCursorDecodeStatus.Invalid)
        {
            return LibraryPullResult.Invalid;
        }
        if (decoded.Status is LibraryPullCursorDecodeStatus.Stale)
        {
            return LibraryPullResult.Stale;
        }
        if (decoded.Baseline is { } baseline)
        {
            return await ReadBaselineAsync(baseline, limit, cancellationToken);
        }
        if (decoded.Changes is { } changes)
        {
            return await ReadChangesAsync(changes, limit, now, cancellationToken);
        }

        throw new InvalidOperationException("A valid library pull cursor has no phase.");
    }

    private async Task<LibraryPullResult> ReadBaselineAsync(
        LibraryPullBaselineCursor cursor,
        int limit,
        CancellationToken cancellationToken)
    {
        LibraryPullBaselinePage page = await reader.ReadBaselineAsync(
            cursor.AccountId,
            cursor.AnchorVersion,
            cursor.AfterLibraryId,
            limit,
            cancellationToken);
        string nextCursor;
        if (page.HasMore)
        {
            if (page.LastLibraryId is not Guid lastLibraryId)
            {
                throw new InvalidOperationException(
                    "A continued library baseline page must expose its last identity.");
            }
            nextCursor = cursorCodec.EncodeBaseline(cursor with
            {
                AfterLibraryId = lastLibraryId,
            });
        }
        else
        {
            long target = await reader.ReadCurrentVersionAsync(
                cursor.AccountId,
                cancellationToken);
            if (target < cursor.AnchorVersion)
            {
                throw new InvalidOperationException(
                    "The account library watermark cannot move backwards.");
            }
            nextCursor = cursorCodec.EncodeChanges(new LibraryPullChangesCursor(
                cursor.AccountId,
                cursor.AnchorVersion,
                target,
                timeProvider.GetUtcNow()));
        }

        return LibraryPullResult.Baseline(page.Items, nextCursor);
    }

    private async Task<LibraryPullResult> ReadChangesAsync(
        LibraryPullChangesCursor cursor,
        int limit,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        long target = cursor.TargetVersion;
        if (cursor.AfterVersion == target)
        {
            target = await reader.ReadCurrentVersionAsync(cursor.AccountId, cancellationToken);
            if (target < cursor.AfterVersion)
            {
                throw new InvalidOperationException(
                    "The account library watermark cannot move backwards.");
            }
            if (target == cursor.AfterVersion)
            {
                return LibraryPullResult.ChangePage(
                    [],
                    cursorCodec.EncodeChanges(cursor with
                    {
                        LineageStartedAtUtc = now,
                    }),
                    now + OfflineLeaseLifetime);
            }
        }

        LibraryPullChangePage page = await reader.ReadChangesAsync(
            cursor.AccountId,
            cursor.AfterVersion,
            target,
            limit,
            cancellationToken);
        long provenAfter;
        if (page.HasMore)
        {
            if (page.LastVersion is not long lastVersion)
            {
                throw new InvalidOperationException(
                    "A continued library change page must expose its last version.");
            }
            provenAfter = lastVersion;
        }
        else
        {
            provenAfter = target;
        }

        DateTimeOffset? leaseExpiresAt = null;
        DateTimeOffset lineageStartedAt = cursor.LineageStartedAtUtc;
        if (provenAfter == target)
        {
            long current = await reader.ReadCurrentVersionAsync(
                cursor.AccountId,
                cancellationToken);
            if (current < target)
            {
                throw new InvalidOperationException(
                    "The account library watermark cannot move backwards.");
            }
            if (current == target)
            {
                lineageStartedAt = now;
                leaseExpiresAt = now + OfflineLeaseLifetime;
            }
        }

        string nextCursor = cursorCodec.EncodeChanges(new LibraryPullChangesCursor(
            cursor.AccountId,
            provenAfter,
            target,
            lineageStartedAt));
        return LibraryPullResult.ChangePage(page.Items, nextCursor, leaseExpiresAt);
    }
}

internal enum LibraryPullStatus
{
    Succeeded,
    Invalid,
    Stale,
}

internal sealed record LibraryPullResult(
    LibraryPullStatus Status,
    LibraryPullCursorPhase? Phase,
    IReadOnlyList<LibraryPullProjection> BaselineItems,
    IReadOnlyList<LibraryPullChange> Changes,
    string? NextCursor,
    DateTimeOffset? OfflineAccessExpiresAtUtc)
{
    internal static readonly LibraryPullResult Invalid = new(
        LibraryPullStatus.Invalid,
        null,
        [],
        [],
        null,
        null);

    internal static readonly LibraryPullResult Stale = new(
        LibraryPullStatus.Stale,
        null,
        [],
        [],
        null,
        null);

    internal static LibraryPullResult Baseline(
        IReadOnlyList<LibraryPullProjection> items,
        string nextCursor) =>
        new(
            LibraryPullStatus.Succeeded,
            LibraryPullCursorPhase.Baseline,
            items,
            [],
            nextCursor,
            null);

    internal static LibraryPullResult ChangePage(
        IReadOnlyList<LibraryPullChange> changes,
        string nextCursor,
        DateTimeOffset? offlineAccessExpiresAtUtc) =>
        new(
            LibraryPullStatus.Succeeded,
            LibraryPullCursorPhase.Changes,
            [],
            changes,
            nextCursor,
            offlineAccessExpiresAtUtc);
}
