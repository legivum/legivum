using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Invitations;
using Legivum.Modules.Libraries.Features.Sync;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Members;

internal sealed class LibraryMemberManagementService(
    LegivumDbContext database,
    LibrarySyncMutationWriter syncWriter,
    IAccountDirectoryReader accountDirectory,
    ILibraryMembershipAuditRecorder auditRecorder,
    InvitationAcceptanceAbuseGuard abuseGuard,
    TimeProvider timeProvider)
{
    internal async Task<ListMembersResult> ListAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        int limit,
        MemberCursor? cursor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ManagementAccessStatus access = await ReadManagementAccessAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        if (access != ManagementAccessStatus.Allowed)
        {
            if (access == ManagementAccessStatus.Forbidden)
            {
                await TryRecordForbiddenAsync(actor, libraryId, "List", cancellationToken);
            }
            return access == ManagementAccessStatus.NotFound
                ? ListMembersResult.NotFound
                : ListMembersResult.Forbidden;
        }

        IQueryable<LibraryMembership> query = database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership => membership.LibraryId == libraryId);
        if (cursor is { } position)
        {
            query = query.Where(membership =>
                membership.JoinedAt < position.JoinedAt ||
                (membership.JoinedAt == position.JoinedAt &&
                 membership.AccountId.CompareTo(position.AccountId) < 0));
        }

        List<LibraryMembership> rows = await query
            .OrderByDescending(membership => membership.JoinedAt)
            .ThenByDescending(membership => membership.AccountId)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(limit);
        }

        IReadOnlyDictionary<Guid, string> usernames =
            await accountDirectory.ReadUsernamesAsync(
                [.. rows.Select(row => row.AccountId)],
                cancellationToken);
        if (usernames.Count != rows.Count)
        {
            throw new InvalidOperationException("A library membership account is unavailable.");
        }

        LibraryMemberListItemResponse[] items =
        [
            .. rows.Select(member => new LibraryMemberListItemResponse(
                member.AccountId,
                usernames[member.AccountId],
                member.Role.ToString(),
                member.JoinedAt)),
        ];
        string? nextCursor = hasMore
            ? MemberCursorCodec.Encode(new MemberCursor(
                rows[^1].JoinedAt,
                rows[^1].AccountId))
            : null;
        return ListMembersResult.Found(new LibraryMemberListResponse(items, nextCursor));
    }

    internal Task<MemberMutationResult> ChangeRoleAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid accountId,
        string? roleValue,
        CancellationToken cancellationToken)
    {
        if (!TryParseManagedRole(roleValue, out LibraryRole role))
        {
            return Task.FromResult(MemberMutationResult.Invalid);
        }

        return MutateAsync(actor, libraryId, accountId, role, remove: false, cancellationToken);
    }

    internal Task<MemberMutationResult> RemoveAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid accountId,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, libraryId, accountId, default, remove: true, cancellationToken);

    private async Task<MemberMutationResult> MutateAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid accountId,
        LibraryRole role,
        bool remove,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (libraryId == Guid.Empty || accountId == Guid.Empty)
        {
            return MemberMutationResult.Invalid;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        Library? library = await database.Set<Library>()
            .FromSqlInterpolated(
                $"SELECT * FROM libraries.libraries WHERE id = {libraryId} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (library is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return MemberMutationResult.NotFound;
        }

        List<LibraryMembership> lockedMemberships = await database.Set<LibraryMembership>()
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM libraries.library_memberships
                WHERE library_id = {libraryId}
                  AND account_id IN ({actor.AccountId}, {accountId})
                ORDER BY account_id
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
        LibraryMembership? actorMembership = lockedMemberships.SingleOrDefault(
            membership => membership.AccountId == actor.AccountId);
        if (actorMembership?.Role is not (LibraryRole.Owner or LibraryRole.Admin))
        {
            await transaction.RollbackAsync(cancellationToken);
            await TryRecordForbiddenAsync(
                actor,
                libraryId,
                remove ? "Remove" : "ChangeRole",
                cancellationToken);
            return MemberMutationResult.Forbidden;
        }

        LibraryMembership? target = lockedMemberships.SingleOrDefault(
            membership => membership.AccountId == accountId);
        if (target is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return MemberMutationResult.NotFound;
        }
        if (target.Role == LibraryRole.Owner)
        {
            await transaction.RollbackAsync(cancellationToken);
            return MemberMutationResult.OwnerProtected;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (remove)
        {
            string removedRole = target.Role.ToString();
            await syncWriter.RemoveAsync(target, now, cancellationToken);
            auditRecorder.RecordMemberRemoved(
                actor,
                libraryId,
                target.AccountId,
                removedRole);
        }
        else if (await syncWriter.ChangeRoleAsync(target, role, now, cancellationToken))
        {
            auditRecorder.RecordMemberRoleChanged(
                actor,
                libraryId,
                target.AccountId,
                role.ToString());
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return MemberMutationResult.Succeeded;
    }

    private async Task<ManagementAccessStatus> ReadManagementAccessAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        LibraryRole? role = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.LibraryId == libraryId &&
                membership.AccountId == accountId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is LibraryRole.Owner or LibraryRole.Admin)
        {
            return ManagementAccessStatus.Allowed;
        }
        if (role is not null)
        {
            return ManagementAccessStatus.Forbidden;
        }

        return await database.Set<Library>().AsNoTracking()
            .AnyAsync(library => library.Id == libraryId, cancellationToken)
            ? ManagementAccessStatus.Forbidden
            : ManagementAccessStatus.NotFound;
    }

    private static bool TryParseManagedRole(string? value, out LibraryRole role) =>
        Enum.TryParse(value, ignoreCase: false, out role) &&
        role is LibraryRole.Admin or LibraryRole.Editor or LibraryRole.Viewer;

    private async Task TryRecordForbiddenAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        string operation,
        CancellationToken cancellationToken)
    {
        using InvitationAuditLease lease = abuseGuard.TryAcquireAudit(
            $"membership:{actor.AccountId:D}:{libraryId:D}:{operation}");
        if (lease.IsAcquired)
        {
            await auditRecorder.TryRecordMembershipManagementDeniedAsync(
                actor,
                libraryId,
                operation,
                cancellationToken);
        }
    }
}

internal sealed record ListMembersResult(
    ListMembersStatus Status,
    LibraryMemberListResponse? Response)
{
    internal static ListMembersResult NotFound { get; } = new(ListMembersStatus.NotFound, null);
    internal static ListMembersResult Forbidden { get; } = new(ListMembersStatus.Forbidden, null);
    internal static ListMembersResult Found(LibraryMemberListResponse response) =>
        new(ListMembersStatus.Found, response);
}

internal enum ListMembersStatus
{
    Found,
    NotFound,
    Forbidden,
}

internal enum MemberMutationResult
{
    Succeeded,
    Invalid,
    NotFound,
    Forbidden,
    OwnerProtected,
}
