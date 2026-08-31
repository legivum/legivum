using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Sync;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Invitations;

internal sealed class LibraryInvitationAcceptanceService(
    LegivumDbContext database,
    LibrarySyncMutationWriter syncWriter,
    ILibraryMembershipAuditRecorder auditRecorder,
    IInvitedAccountProvisioner invitedAccountProvisioner,
    IInstanceAdministrationReader administrationReader,
    InvitationAcceptanceAbuseGuard abuseGuard,
    TimeProvider timeProvider)
{
    private const string MembershipConstraint = "pk_library_memberships";

    internal async Task<AcceptInvitationResult> AcceptExistingAsync(
        AuthenticatedRequestActor actor,
        string? credential,
        string clientPartition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        using InvitationAbuseLease lease = abuseGuard.TryAcquire(
            clientPartition,
            credential);
        if (!lease.IsAcquired)
        {
            if (lease.ShouldAuditRejection)
            {
                await auditRecorder.TryRecordInvitationRateLimitedAsync(
                    lease.SubjectDigest,
                    cancellationToken);
            }
            return AcceptInvitationResult.RateLimited(lease.RetryAfter);
        }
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

        LibraryRole? issuerRole = await LockIssuerRoleAsync(
            invitation.LibraryId,
            invitation.IssuerAccountId,
            cancellationToken);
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

        InvitationTransitionResult transition = invitation.Consume(
            invitation.Revision,
            now);
        if (transition != InvitationTransitionResult.Applied)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AcceptInvitationResult.Invalid;
        }

        LibraryMembership membership = await syncWriter.CreateInvitedAsync(
            invitation.LibraryId,
            actor.AccountId,
            invitation.Role,
            now,
            now,
            cancellationToken);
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

    internal async Task<AcceptNewInvitationResult> AcceptNewAsync(
        string? invitationCredential,
        string? username,
        string? password,
        string clientPartition,
        CancellationToken cancellationToken)
    {
        using InvitationAbuseLease lease = abuseGuard.TryAcquire(
            clientPartition,
            invitationCredential);
        if (!lease.IsAcquired)
        {
            if (lease.ShouldAuditRejection)
            {
                await auditRecorder.TryRecordInvitationRateLimitedAsync(
                    lease.SubjectDigest,
                    cancellationToken);
            }
            return AcceptNewInvitationResult.RateLimited(lease.RetryAfter);
        }
        if (password is null || password.Length is < 12 or > 128)
        {
            return AcceptNewInvitationResult.Invalid;
        }
        if (!InvitationCredentialCodec.TryHash(
            invitationCredential,
            out short credentialVersion,
            out byte[] credentialHash))
        {
            return AcceptNewInvitationResult.Invalid;
        }

        await using var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken);
        try
        {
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

            DateTimeOffset now = timeProvider.GetUtcNow();
            if (invitation is null ||
                !invitation.IsPendingAt(now) ||
                !invitation.AllowsAccountCreation)
            {
                await RollbackAndClearAsync(transaction, cancellationToken);
                return AcceptNewInvitationResult.Invalid;
            }

            LibraryRole? issuerRole = await LockIssuerRoleAsync(
                invitation.LibraryId,
                invitation.IssuerAccountId,
                cancellationToken);
            ActiveAccountAdministration? administration =
                await administrationReader.LockActiveAccountAsync(
                    invitation.IssuerAccountId,
                    cancellationToken);
            if (issuerRole is not (LibraryRole.Owner or LibraryRole.Admin) ||
                administration?.IsInstanceAdministrator != true ||
                database.Entry(invitation).State != EntityState.Unchanged)
            {
                await RollbackAndClearAsync(transaction, cancellationToken);
                return AcceptNewInvitationResult.AccountCreationNotAllowed;
            }

            InvitedAccountProvisioningResult provisioned =
                await invitedAccountProvisioner.ProvisionAsync(
                    new InvitedAccountProvisioningRequest(
                        username ?? string.Empty,
                        password,
                        invitation.LibraryId,
                        invitation.Id,
                        invitation.Role.ToString()),
                    cancellationToken);
            if (provisioned.Status ==
                InvitedAccountProvisioningStatus.UsernameUnavailable)
            {
                await RollbackAndClearAsync(transaction, cancellationToken);
                return AcceptNewInvitationResult.UsernameUnavailable;
            }
            if (provisioned.Status != InvitedAccountProvisioningStatus.Success)
            {
                await RollbackAndClearAsync(transaction, cancellationToken);
                return AcceptNewInvitationResult.Invalid;
            }

            if (invitation.Consume(invitation.Revision, now) !=
                InvitationTransitionResult.Applied)
            {
                await RollbackAndClearAsync(transaction, cancellationToken);
                return AcceptNewInvitationResult.Invalid;
            }

            await syncWriter.CreateInvitedAsync(
                invitation.LibraryId,
                provisioned.AccountId,
                invitation.Role,
                now,
                now,
                cancellationToken);
            auditRecorder.RecordInvitationAccepted(
                new AuthenticatedRequestActor(
                    provisioned.AccountId,
                    provisioned.SessionId,
                    IsInstanceAdmin: false),
                invitation.LibraryId,
                invitation.Id,
                invitation.Role.ToString());
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return AcceptNewInvitationResult.Accepted(
                provisioned.AccountId,
                provisioned.Username,
                invitation.LibraryId,
                invitation.Role.ToString(),
                provisioned.SessionToken,
                provisioned.SessionExpiresAt);
        }
        catch
        {
            await RollbackAndClearAsync(transaction, cancellationToken);
            throw;
        }
    }

    internal async Task<InspectInvitationResult> InspectAsync(
        string? credential,
        string clientPartition,
        CancellationToken cancellationToken)
    {
        using InvitationAbuseLease lease = abuseGuard.TryAcquire(
            clientPartition,
            credential);
        if (!lease.IsAcquired)
        {
            if (lease.ShouldAuditRejection)
            {
                await auditRecorder.TryRecordInvitationRateLimitedAsync(
                    lease.SubjectDigest,
                    cancellationToken);
            }
            return InspectInvitationResult.RateLimited(lease.RetryAfter);
        }
        if (!InvitationCredentialCodec.TryHash(
            credential,
            out short credentialVersion,
            out byte[] credentialHash))
        {
            return InspectInvitationResult.Invalid;
        }

        LibraryInvitation? invitation;
        try
        {
            invitation = await database.Set<LibraryInvitation>()
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    candidate =>
                        candidate.CredentialVersion == credentialVersion &&
                        candidate.CredentialHash == credentialHash,
                    cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(credentialHash);
        }
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (invitation is null || !invitation.IsPendingAt(now))
        {
            return InspectInvitationResult.Invalid;
        }

        string? libraryName = await database.Set<Library>()
            .AsNoTracking()
            .Where(library => library.Id == invitation.LibraryId)
            .Select(library => library.Name)
            .SingleOrDefaultAsync(cancellationToken);
        LibraryRole? issuerRole = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.LibraryId == invitation.LibraryId &&
                membership.AccountId == invitation.IssuerAccountId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);
        IReadOnlySet<Guid> administratorIds =
            await administrationReader.ReadActiveAdministratorIdsAsync(
                [invitation.IssuerAccountId],
                cancellationToken);
        if (libraryName is null || issuerRole is not (LibraryRole.Owner or LibraryRole.Admin))
        {
            return InspectInvitationResult.Invalid;
        }

        bool effectiveAccountCreation = invitation.AllowsAccountCreation &&
            administratorIds.Contains(invitation.IssuerAccountId);
        return InspectInvitationResult.Valid(new InspectLibraryInvitationResponse(
            libraryName,
            invitation.Role.ToString(),
            invitation.ExpiresAt,
            effectiveAccountCreation));
    }

    private async Task RollbackAndClearAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        await transaction.RollbackAsync(cancellationToken);
        database.ChangeTracker.Clear();
    }

    private async Task<LibraryRole?> LockIssuerRoleAsync(
        Guid libraryId,
        Guid issuerAccountId,
        CancellationToken cancellationToken)
    {
        LibraryMembership? membership = await database.Set<LibraryMembership>()
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM libraries.library_memberships
                WHERE library_id = {libraryId} AND account_id = {issuerAccountId}
                FOR UPDATE
                """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return membership?.Role;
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
    AcceptLibraryInvitationResponse? Membership,
    TimeSpan RetryAfter)
{
    internal static AcceptInvitationResult Invalid { get; } =
        new(AcceptInvitationStatus.Invalid, null, TimeSpan.Zero);
    internal static AcceptInvitationResult AlreadyMember { get; } =
        new(AcceptInvitationStatus.AlreadyMember, null, TimeSpan.Zero);
    internal static AcceptInvitationResult RateLimited(TimeSpan retryAfter) =>
        new(AcceptInvitationStatus.RateLimited, null, retryAfter);
    internal static AcceptInvitationResult Accepted(
        AcceptLibraryInvitationResponse response) =>
        new(AcceptInvitationStatus.Accepted, response, TimeSpan.Zero);
}

internal enum AcceptInvitationStatus
{
    Accepted,
    Invalid,
    AlreadyMember,
    RateLimited,
}

internal sealed record AcceptNewInvitationResult(
    AcceptNewInvitationStatus Status,
    Guid AccountId,
    string Username,
    Guid LibraryId,
    string Role,
    string SessionToken,
    DateTimeOffset SessionExpiresAt,
    TimeSpan RetryAfter)
{
    internal static AcceptNewInvitationResult Invalid { get; } =
        Empty(AcceptNewInvitationStatus.Invalid);
    internal static AcceptNewInvitationResult UsernameUnavailable { get; } =
        Empty(AcceptNewInvitationStatus.UsernameUnavailable);
    internal static AcceptNewInvitationResult AccountCreationNotAllowed { get; } =
        Empty(AcceptNewInvitationStatus.AccountCreationNotAllowed);
    internal static AcceptNewInvitationResult RateLimited(TimeSpan retryAfter) =>
        Empty(AcceptNewInvitationStatus.RateLimited) with { RetryAfter = retryAfter };

    internal static AcceptNewInvitationResult Accepted(
        Guid accountId,
        string username,
        Guid libraryId,
        string role,
        string sessionToken,
        DateTimeOffset sessionExpiresAt) =>
        new(
            AcceptNewInvitationStatus.Accepted,
            accountId,
            username,
            libraryId,
            role,
            sessionToken,
            sessionExpiresAt,
            TimeSpan.Zero);

    private static AcceptNewInvitationResult Empty(
        AcceptNewInvitationStatus status) =>
        new(status, Guid.Empty, string.Empty, Guid.Empty, string.Empty, string.Empty, default, TimeSpan.Zero);
}

internal enum AcceptNewInvitationStatus
{
    Accepted,
    Invalid,
    UsernameUnavailable,
    AccountCreationNotAllowed,
    RateLimited,
}

internal sealed record InspectInvitationResult(
    InspectInvitationStatus Status,
    InspectLibraryInvitationResponse? Invitation,
    TimeSpan RetryAfter)
{
    internal static InspectInvitationResult Invalid { get; } =
        new(InspectInvitationStatus.Invalid, null, TimeSpan.Zero);
    internal static InspectInvitationResult Valid(InspectLibraryInvitationResponse invitation) =>
        new(InspectInvitationStatus.Valid, invitation, TimeSpan.Zero);
    internal static InspectInvitationResult RateLimited(TimeSpan retryAfter) =>
        new(InspectInvitationStatus.RateLimited, null, retryAfter);
}

internal enum InspectInvitationStatus
{
    Valid,
    Invalid,
    RateLimited,
}
