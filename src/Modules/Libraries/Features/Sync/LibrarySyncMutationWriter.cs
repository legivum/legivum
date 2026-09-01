using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Sync;

/// <summary>
/// The single Libraries-owned primitive that may mutate
/// <see cref="LibraryMembership"/> rows. Every membership writer path
/// (owner creation, invitation acceptance, role change, removal) allocates
/// the account's next monotonic sync version and records the compact
/// change journal row through this type inside the caller's ambient
/// transaction, so the membership write, the version allocation and the
/// journal upsert commit or roll back together.
/// </summary>
internal sealed class LibrarySyncMutationWriter(LegivumDbContext database)
{
    /// <summary>
    /// Minimum retention window for a removed-membership tombstone row
    /// (D-109 decision gate: 35 days, at least five days past the longest
    /// 30 day incremental cursor lineage).
    /// </summary>
    internal static readonly TimeSpan TombstoneRetention = TimeSpan.FromDays(35);

    internal async Task<LibraryMembership> CreateOwnerAsync(
        Guid libraryId,
        Guid accountId,
        DateTimeOffset joinedAt,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        LibraryMembership membership = LibraryMembership.CreateOwner(
            libraryId,
            accountId,
            joinedAt);
        await AddAsync(membership, now, cancellationToken);
        return membership;
    }

    internal async Task<LibraryMembership> CreateInvitedAsync(
        Guid libraryId,
        Guid accountId,
        LibraryRole role,
        DateTimeOffset joinedAt,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        LibraryMembership membership = LibraryMembership.CreateInvited(
            libraryId,
            accountId,
            role,
            joinedAt);
        await AddAsync(membership, now, cancellationToken);
        return membership;
    }

    /// <summary>
    /// Changes an already-loaded, transaction-locked membership's role.
    /// Returns <see langword="false"/> without allocating a version or
    /// writing a journal row when the role is an idempotent no-op.
    /// </summary>
    internal async Task<bool> ChangeRoleAsync(
        LibraryMembership membership,
        LibraryRole role,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(membership);
        EnsureAmbientTransaction();
        if (!membership.ChangeRole(role))
        {
            return false;
        }

        long version = await AllocateVersionAsync(membership.AccountId, cancellationToken);
        membership.AssignSyncVersion(version);
        await UpsertJournalAsync(
            membership.AccountId,
            membership.LibraryId,
            version,
            now,
            cancellationToken);
        return true;
    }

    /// <summary>
    /// Removes an already-loaded, transaction-locked membership and writes
    /// its content-free removed tombstone in the same transaction.
    /// </summary>
    internal async Task RemoveAsync(
        LibraryMembership membership,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(membership);
        EnsureAmbientTransaction();
        long version = await AllocateVersionAsync(membership.AccountId, cancellationToken);
        database.Remove(membership);
        await UpsertJournalRemovedAsync(
            membership.AccountId,
            membership.LibraryId,
            version,
            now,
            now + TombstoneRetention,
            cancellationToken);
    }

    private async Task AddAsync(
        LibraryMembership membership,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        EnsureAmbientTransaction();
        long version = await AllocateVersionAsync(membership.AccountId, cancellationToken);
        membership.AssignSyncVersion(version);
        database.Add(membership);
        await UpsertJournalAsync(
            membership.AccountId,
            membership.LibraryId,
            version,
            now,
            cancellationToken);
    }

    private void EnsureAmbientTransaction()
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Library membership sync mutations require an ambient database transaction.");
        }
    }

    private async Task<long> AllocateVersionAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        AccountLibrarySyncState? state = await LockStateAsync(accountId, cancellationToken);
        if (state is null)
        {
            await database.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO libraries.account_library_sync_states (account_id, current_version)
                VALUES ({accountId}, 0)
                ON CONFLICT (account_id) DO NOTHING
                """,
                cancellationToken);
            state = await LockStateAsync(accountId, cancellationToken);
            if (state is null)
            {
                throw new InvalidOperationException(
                    "Account library sync state must exist after insert.");
            }
        }

        long nextVersion = state.CurrentVersion + 1;
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE libraries.account_library_sync_states
            SET current_version = {nextVersion}
            WHERE account_id = {accountId}
            """,
            cancellationToken);
        return nextVersion;
    }

    private async Task<AccountLibrarySyncState?> LockStateAsync(
        Guid accountId,
        CancellationToken cancellationToken) =>
        await database.Set<AccountLibrarySyncState>()
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM libraries.account_library_sync_states
                WHERE account_id = {accountId}
                FOR UPDATE
                """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

    private async Task UpsertJournalAsync(
        Guid accountId,
        Guid libraryId,
        long version,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken) =>
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            VALUES ({accountId}, {libraryId}, 'Upserted', {version}, {occurredAt}, NULL)
            ON CONFLICT (account_id, library_id) DO UPDATE
            SET state = 'Upserted',
                version = EXCLUDED.version,
                occurred_at = EXCLUDED.occurred_at,
                removed_expires_at = NULL
            """,
            cancellationToken);

    private async Task UpsertJournalRemovedAsync(
        Guid accountId,
        Guid libraryId,
        long version,
        DateTimeOffset occurredAt,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken) =>
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            VALUES ({accountId}, {libraryId}, 'Removed', {version}, {occurredAt}, {expiresAt})
            ON CONFLICT (account_id, library_id) DO UPDATE
            SET state = 'Removed',
                version = EXCLUDED.version,
                occurred_at = EXCLUDED.occurred_at,
                removed_expires_at = EXCLUDED.removed_expires_at
            """,
            cancellationToken);
}
