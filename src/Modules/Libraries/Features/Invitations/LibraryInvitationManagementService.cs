using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Invitations;

internal sealed class LibraryInvitationManagementService(
    LegivumDbContext database,
    ILibraryMembershipAuditRecorder auditRecorder,
    IInstanceAdministrationReader administrationReader,
    InvitationAcceptanceAbuseGuard abuseGuard,
    TimeProvider timeProvider)
{
    private const string CreationRequestConstraint =
        "ux_library_invitations_issuer_request";

    internal async Task<CreateInvitationResult> CreateAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid requestId,
        string? roleValue,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (libraryId == Guid.Empty || requestId == Guid.Empty ||
            !TryParseInvitableRole(roleValue, out LibraryRole role))
        {
            return CreateInvitationResult.Invalid;
        }

        await using var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken);
        ManagementAccessStatus access = await LockManagementAccessAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        if (access == ManagementAccessStatus.NotFound)
        {
            await transaction.RollbackAsync(cancellationToken);
            return CreateInvitationResult.NotFound;
        }
        if (access == ManagementAccessStatus.Forbidden)
        {
            await transaction.RollbackAsync(cancellationToken);
            await TryRecordForbiddenAsync(actor, libraryId, "Create", cancellationToken);
            return CreateInvitationResult.Forbidden;
        }

        ActiveAccountAdministration? administration =
            await administrationReader.LockActiveAccountAsync(
                actor.AccountId,
                cancellationToken);
        if (administration is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            await TryRecordForbiddenAsync(actor, libraryId, "Create", cancellationToken);
            return CreateInvitationResult.Forbidden;
        }

        bool allowsAccountCreation = administration.IsInstanceAdministrator;
        IssuedInvitationCredential issued = InvitationCredentialCodec.Issue();
        DateTimeOffset now = timeProvider.GetUtcNow();
        LibraryInvitation invitation = LibraryInvitation.Create(
            libraryId,
            actor.AccountId,
            role,
            allowsAccountCreation,
            issued.Hash,
            issued.Version,
            requestId,
            now,
            now.AddDays(7));

        database.Add(invitation);
        auditRecorder.RecordInvitationCreated(
            actor,
            libraryId,
            invitation.Id,
            invitation.Role.ToString());
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return CreateInvitationResult.Created(
                new CreateLibraryInvitationResponse(
                    invitation.Id,
                    invitation.Role.ToString(),
                    invitation.AllowsAccountCreation,
                    issued.Credential,
                    invitation.ExpiresAt,
                    invitation.Revision));
        }
        catch (DbUpdateException exception) when (
            IsCreationRequestConflict(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();

            LibraryInvitation? existing = await database.Set<LibraryInvitation>()
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    candidate =>
                        candidate.LibraryId == libraryId &&
                        candidate.IssuerAccountId == actor.AccountId &&
                        candidate.CreationRequestId == requestId,
                    cancellationToken);
            if (existing is null)
            {
                throw;
            }

            return existing.Role == role &&
                existing.AllowsAccountCreation == allowsAccountCreation
                ? CreateInvitationResult.CredentialAlreadyIssued
                : CreateInvitationResult.IdempotencyConflict;
        }
    }

    internal async Task<ListInvitationsResult> ListAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        int limit,
        InvitationCursor? cursor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ManagementAccessStatus access = await ReadManagementAccessAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        if (access == ManagementAccessStatus.NotFound)
        {
            return ListInvitationsResult.NotFound;
        }
        if (access == ManagementAccessStatus.Forbidden)
        {
            await TryRecordForbiddenAsync(actor, libraryId, "List", cancellationToken);
            return ListInvitationsResult.Forbidden;
        }

        IQueryable<LibraryInvitation> query = database.Set<LibraryInvitation>()
            .AsNoTracking()
            .Where(invitation =>
                invitation.LibraryId == libraryId &&
                invitation.ConsumedAt == null &&
                invitation.RevokedAt == null &&
                invitation.ExpiresAt > DateTimeOffset.UtcNow);
        if (cursor is { } position)
        {
            query = query.Where(invitation =>
                invitation.CreatedAt < position.CreatedAt ||
                (invitation.CreatedAt == position.CreatedAt &&
                 invitation.Id.CompareTo(position.InvitationId) < 0));
        }

        List<LibraryInvitation> rows = await query
            .OrderByDescending(invitation => invitation.CreatedAt)
            .ThenByDescending(invitation => invitation.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(limit);
        }

        Guid[] issuerIds = [.. rows.Select(row => row.IssuerAccountId).Distinct()];
        Dictionary<Guid, LibraryRole> issuerRoles = await database
            .Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.LibraryId == libraryId &&
                issuerIds.Contains(membership.AccountId))
            .ToDictionaryAsync(
                membership => membership.AccountId,
                membership => membership.Role,
                cancellationToken);
        IReadOnlySet<Guid> administratorIds =
            await administrationReader.ReadActiveAdministratorIdsAsync(
                issuerIds,
                cancellationToken);

        LibraryInvitationListItemResponse[] items =
        [
            .. rows.Select(invitation => new LibraryInvitationListItemResponse(
                invitation.Id,
                invitation.Role.ToString(),
                invitation.AllowsAccountCreation,
                invitation.AllowsAccountCreation &&
                    issuerRoles.TryGetValue(
                        invitation.IssuerAccountId,
                        out LibraryRole issuerRole) &&
                    issuerRole is LibraryRole.Owner or LibraryRole.Admin &&
                    administratorIds.Contains(invitation.IssuerAccountId),
                invitation.ExpiresAt,
                invitation.Revision,
                invitation.CreatedAt)),
        ];
        string? nextCursor = hasMore
            ? InvitationCursorCodec.Encode(new InvitationCursor(
                rows[^1].CreatedAt,
                rows[^1].Id))
            : null;
        return ListInvitationsResult.Found(
            new LibraryInvitationListResponse(items, nextCursor));
    }

    internal async Task<RevokeInvitationResult> RevokeAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid invitationId,
        long expectedRevision,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (libraryId == Guid.Empty || invitationId == Guid.Empty || expectedRevision < 1)
        {
            return RevokeInvitationResult.Invalid;
        }

        await using var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken);
        LibraryInvitation? invitation = await database.Set<LibraryInvitation>()
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM libraries.library_invitations
                WHERE id = {invitationId} AND library_id = {libraryId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        ManagementAccessStatus access = await LockManagementAccessAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        if (access == ManagementAccessStatus.NotFound)
        {
            await transaction.RollbackAsync(cancellationToken);
            return RevokeInvitationResult.NotFound;
        }
        if (access == ManagementAccessStatus.Forbidden)
        {
            await transaction.RollbackAsync(cancellationToken);
            await TryRecordForbiddenAsync(actor, libraryId, "Revoke", cancellationToken);
            return RevokeInvitationResult.Forbidden;
        }
        if (invitation is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return RevokeInvitationResult.NotFound;
        }

        InvitationTransitionResult transition = invitation.Revoke(
            expectedRevision,
            timeProvider.GetUtcNow());
        if (transition == InvitationTransitionResult.RevisionConflict)
        {
            await transaction.RollbackAsync(cancellationToken);
            return RevokeInvitationResult.RevisionConflict;
        }
        if (transition == InvitationTransitionResult.NotPending)
        {
            await transaction.RollbackAsync(cancellationToken);
            return RevokeInvitationResult.NotPending;
        }

        auditRecorder.RecordInvitationRevoked(
            actor,
            libraryId,
            invitation.Id,
            invitation.Role.ToString());
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return RevokeInvitationResult.Revoked;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            return RevokeInvitationResult.RevisionConflict;
        }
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

        bool exists = await database.Set<Library>()
            .AsNoTracking()
            .AnyAsync(library => library.Id == libraryId, cancellationToken);
        return exists
            ? ManagementAccessStatus.Forbidden
            : ManagementAccessStatus.NotFound;
    }

    private async Task<ManagementAccessStatus> LockManagementAccessAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        LibraryMembership? membership = await database.Set<LibraryMembership>()
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM libraries.library_memberships
                WHERE library_id = {libraryId} AND account_id = {accountId}
                FOR UPDATE
                """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (membership?.Role is LibraryRole.Owner or LibraryRole.Admin)
        {
            return ManagementAccessStatus.Allowed;
        }
        if (membership is not null)
        {
            return ManagementAccessStatus.Forbidden;
        }

        bool exists = await database.Set<Library>()
            .AsNoTracking()
            .AnyAsync(library => library.Id == libraryId, cancellationToken);
        return exists
            ? ManagementAccessStatus.Forbidden
            : ManagementAccessStatus.NotFound;
    }

    private static bool TryParseInvitableRole(
        string? value,
        out LibraryRole role) =>
        Enum.TryParse(value, ignoreCase: false, out role) &&
        role is LibraryRole.Admin or LibraryRole.Editor or LibraryRole.Viewer;

    private async Task TryRecordForbiddenAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        string operation,
        CancellationToken cancellationToken)
    {
        using InvitationAuditLease lease = abuseGuard.TryAcquireAudit(
            $"management:{actor.AccountId:D}:{libraryId:D}:{operation}");
        if (lease.IsAcquired)
        {
            await auditRecorder.TryRecordInvitationManagementDeniedAsync(
                actor,
                libraryId,
                operation,
                cancellationToken);
        }
    }

    private static bool IsCreationRequestConflict(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                    string.Equals(
                        postgres.ConstraintName,
                        CreationRequestConstraint,
                        StringComparison.Ordinal);
            }
        }

        return false;
    }
}

internal sealed record CreateInvitationResult(
    CreateInvitationStatus Status,
    CreateLibraryInvitationResponse? Invitation)
{
    internal static CreateInvitationResult Invalid { get; } = new(CreateInvitationStatus.Invalid, null);
    internal static CreateInvitationResult NotFound { get; } = new(CreateInvitationStatus.NotFound, null);
    internal static CreateInvitationResult Forbidden { get; } = new(CreateInvitationStatus.Forbidden, null);
    internal static CreateInvitationResult CredentialAlreadyIssued { get; } = new(CreateInvitationStatus.CredentialAlreadyIssued, null);
    internal static CreateInvitationResult IdempotencyConflict { get; } = new(CreateInvitationStatus.IdempotencyConflict, null);
    internal static CreateInvitationResult Created(CreateLibraryInvitationResponse response) =>
        new(CreateInvitationStatus.Created, response);
}

internal enum CreateInvitationStatus
{
    Created,
    Invalid,
    NotFound,
    Forbidden,
    CredentialAlreadyIssued,
    IdempotencyConflict,
}

internal sealed record ListInvitationsResult(
    ListInvitationsStatus Status,
    LibraryInvitationListResponse? Response)
{
    internal static ListInvitationsResult NotFound { get; } = new(ListInvitationsStatus.NotFound, null);
    internal static ListInvitationsResult Forbidden { get; } = new(ListInvitationsStatus.Forbidden, null);
    internal static ListInvitationsResult Found(LibraryInvitationListResponse response) =>
        new(ListInvitationsStatus.Found, response);
}

internal enum ListInvitationsStatus
{
    Found,
    NotFound,
    Forbidden,
}

internal enum RevokeInvitationResult
{
    Revoked,
    Invalid,
    NotFound,
    Forbidden,
    RevisionConflict,
    NotPending,
}

internal enum ManagementAccessStatus
{
    Allowed,
    NotFound,
    Forbidden,
}
