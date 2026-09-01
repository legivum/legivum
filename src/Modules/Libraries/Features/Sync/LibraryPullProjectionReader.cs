using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Sync;

internal sealed class LibraryPullProjectionReader(LegivumDbContext database)
    : ILibraryPullProjectionReader
{
    public async Task<long> CaptureAnchorAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(
            cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO libraries.account_library_sync_states (account_id, current_version)
            VALUES ({accountId}, 0)
            ON CONFLICT (account_id) DO NOTHING
            """,
            cancellationToken);
        long anchor = await database.Set<AccountLibrarySyncState>()
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM libraries.account_library_sync_states
                WHERE account_id = {accountId}
                FOR UPDATE
                """)
            .AsNoTracking()
            .Select(state => state.CurrentVersion)
            .SingleAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return anchor;
    }

    public async Task<long> ReadCurrentVersionAsync(
        Guid accountId,
        CancellationToken cancellationToken) =>
        await database.Set<AccountLibrarySyncState>()
            .AsNoTracking()
            .Where(state => state.AccountId == accountId)
            .Select(state => (long?)state.CurrentVersion)
            .SingleOrDefaultAsync(cancellationToken) ?? 0;

    public async Task<LibraryPullBaselinePage> ReadBaselineAsync(
        Guid accountId,
        long anchorVersion,
        Guid? afterLibraryId,
        int limit,
        CancellationToken cancellationToken)
    {
        ValidateRange(accountId, anchorVersion, limit);
        var query = database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.AccountId == accountId &&
                membership.SyncVersion <= anchorVersion);
        if (afterLibraryId is Guid after)
        {
            query = query.Where(membership => membership.LibraryId.CompareTo(after) > 0);
        }

        var membershipRows = await query
            .OrderBy(membership => membership.LibraryId)
            .Select(membership => new
            {
                membership.LibraryId,
                membership.Role,
                membership.JoinedAt,
                membership.SyncVersion,
            })
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        bool hasMore = membershipRows.Count > limit;
        if (hasMore)
        {
            membershipRows.RemoveAt(limit);
        }

        Guid[] libraryIds = [.. membershipRows.Select(row => row.LibraryId)];
        Dictionary<Guid, BaselineLibraryRow> libraries = libraryIds.Length == 0
            ? []
            : await database.Set<Library>()
                .AsNoTracking()
                .Where(library => libraryIds.Contains(library.Id))
                .Select(library => new BaselineLibraryRow(
                    library.Id,
                    library.Name,
                    library.Description,
                    library.IsVisibleOnProfile,
                    library.CreatedAt))
                .ToDictionaryAsync(library => library.Id, cancellationToken);
        List<LibraryPullProjection> rows =
        [
            .. membershipRows.Select(membership =>
            {
                BaselineLibraryRow library = libraries.GetValueOrDefault(membership.LibraryId)
                    ?? throw new InvalidOperationException(
                        "A library membership references an unavailable library.");
                return new LibraryPullProjection(
                    library.Id,
                    library.Name,
                    library.Description,
                    library.IsVisibleOnProfile,
                    membership.Role.ToString(),
                    library.CreatedAt,
                    membership.JoinedAt,
                    membership.SyncVersion);
            }),
        ];

        return new LibraryPullBaselinePage(
            rows,
            hasMore,
            rows.Count == 0 ? null : rows[^1].LibraryId);
    }

    public async Task<LibraryPullChangePage> ReadChangesAsync(
        Guid accountId,
        long afterVersion,
        long targetVersion,
        int limit,
        CancellationToken cancellationToken)
    {
        ValidateRange(accountId, targetVersion, limit);
        if (afterVersion < 0 || afterVersion > targetVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(afterVersion));
        }

        List<ChangeRow> rows = await database.Set<LibraryChangeJournalEntry>()
            .AsNoTracking()
            .Where(entry =>
                entry.AccountId == accountId &&
                entry.Version > afterVersion &&
                entry.Version <= targetVersion)
            .GroupJoin(
                database.Set<LibraryMembership>().AsNoTracking()
                    .Where(membership => membership.AccountId == accountId),
                entry => new { entry.AccountId, entry.LibraryId },
                membership => new { membership.AccountId, membership.LibraryId },
                (entry, memberships) => new { entry, memberships })
            .SelectMany(
                item => item.memberships.DefaultIfEmpty(),
                (item, membership) => new { item.entry, membership })
            .GroupJoin(
                database.Set<Library>().AsNoTracking(),
                item => item.entry.LibraryId,
                library => library.Id,
                (item, libraries) => new { item.entry, item.membership, libraries })
            .SelectMany(
                item => item.libraries.DefaultIfEmpty(),
                (item, library) => new { item.entry, item.membership, library })
            .OrderBy(item => item.entry.Version)
            .ThenBy(item => item.entry.LibraryId)
            .Select(item => new ChangeRow(
                item.entry.LibraryId,
                item.entry.Version,
                item.entry.State,
                item.entry.OccurredAt,
                item.entry.RemovedExpiresAt,
                item.membership == null || item.library == null
                    ? null
                    : new LibraryPullProjection(
                        item.library.Id,
                        item.library.Name,
                        item.library.Description,
                        item.library.IsVisibleOnProfile,
                        item.membership.Role.ToString(),
                        item.library.CreatedAt,
                        item.membership.JoinedAt,
                        item.membership.SyncVersion)))
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(limit);
        }

        LibraryPullChange[] changes =
        [
            .. rows.Select(row => new LibraryPullChange(
                row.LibraryId,
                row.Version,
                row.State is LibraryChangeState.Removed
                    ? LibraryPullChangeKind.Removed
                    : LibraryPullChangeKind.Upserted,
                row.OccurredAt,
                row.RemovedExpiresAt,
                row.State is LibraryChangeState.Upserted ? row.Projection : null)),
        ];
        return new LibraryPullChangePage(
            changes,
            hasMore,
            changes.Length == 0 ? null : changes[^1].Version);
    }

    private static void ValidateRange(Guid accountId, long version, int limit)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Account identity is required.", nameof(accountId));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        if (limit is < 1 or > 500)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }
    }

    private sealed record ChangeRow(
        Guid LibraryId,
        long Version,
        LibraryChangeState State,
        DateTimeOffset OccurredAt,
        DateTimeOffset? RemovedExpiresAt,
        LibraryPullProjection? Projection);

    private sealed record BaselineLibraryRow(
        Guid Id,
        string Name,
        string? Description,
        bool IsVisibleOnProfile,
        DateTimeOffset CreatedAt);
}
