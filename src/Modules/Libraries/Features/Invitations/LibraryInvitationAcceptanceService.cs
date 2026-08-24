using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Invitations;

internal sealed class LibraryInvitationAcceptanceService(
    LegivumDbContext database,
    ILibraryMembershipAuditRecorder auditRecorder,
    TimeProvider timeProvider)
{
    private const string MembershipConstraint = "pk_library_memberships";

    internal async Task<AcceptInvitationResult> AcceptExistingAsync(
        AuthenticatedRequestActor actor,
        string? credential,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!InvitationCredentialCodec.TryHash(
            credential,
            out short credentialVersion,
            out byte[] credentialHash))
        {
            return AcceptInvitationResult.Invalid;
        }

        await using var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken);
        LibraryInvitation? invitation;
        try
        {
            invitation = await database.Set<LibraryInvitation>()
                .FromSqlInterpolated(
                    $"""
                    SELECT *
                    FROM libraries.library_invitations
                    WHERE credential_version = {credentialVersion}
                      AND credential_hash = {credentialHash}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(credentialHash);
        }
        if (invitation is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AcceptInvitationResult.Invalid;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!invitation.IsPendingAt(now))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AcceptInvitationResult.Invalid;
        }

        LibraryRole? issuerRole = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.LibraryId == invitation.LibraryId &&
                membership.AccountId == invitation.IssuerAccountId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (issuerRole is not (LibraryRole.Owner or LibraryRole.Admin))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AcceptInvitationResult.Invalid;
        }

        bool alreadyMember = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .AnyAsync(
                membership =>
                    membership.LibraryId == invitation.LibraryId &&
                    membership.AccountId == actor.AccountId,
                cancellationToken);
        if (alreadyMember)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AcceptInvitationResult.AlreadyMember;
        }

        LibraryMembership membership = LibraryMembership.CreateInvited(
            invitation.LibraryId,
            actor.AccountId,
            invitation.Role,
            now);
        InvitationTransitionResult transition = invitation.Consume(
            invitation.Revision,
            now);
        if (transition != InvitationTransitionResult.Applied)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AcceptInvitationResult.Invalid;
        }

        database.Add(membership);
        auditRecorder.RecordInvitationAccepted(
            actor,
            invitation.LibraryId,
            invitation.Id,
            invitation.Role.ToString());
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return AcceptInvitationResult.Accepted(
                new AcceptLibraryInvitationResponse(
                    membership.LibraryId,
                    membership.Role.ToString(),
                    membership.JoinedAt));
        }
        catch (DbUpdateException exception) when (IsMembershipConflict(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            return AcceptInvitationResult.AlreadyMember;
        }
    }

    private static bool IsMembershipConflict(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                    string.Equals(
                        postgres.ConstraintName,
                        MembershipConstraint,
                        StringComparison.Ordinal);
            }
        }

        return false;
    }
}

internal sealed record AcceptInvitationResult(
    AcceptInvitationStatus Status,
    AcceptLibraryInvitationResponse? Membership)
{
    internal static AcceptInvitationResult Invalid { get; } =
        new(AcceptInvitationStatus.Invalid, null);
    internal static AcceptInvitationResult AlreadyMember { get; } =
        new(AcceptInvitationStatus.AlreadyMember, null);
    internal static AcceptInvitationResult Accepted(
        AcceptLibraryInvitationResponse response) =>
        new(AcceptInvitationStatus.Accepted, response);
}

internal enum AcceptInvitationStatus
{
    Accepted,
    Invalid,
    AlreadyMember,
}
