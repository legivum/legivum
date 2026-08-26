using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;

namespace Legivum.Modules.IdentityAccess.Features.Auditing;

internal sealed class LibraryMembershipAuditRecorder(
    LegivumDbContext database,
    TimeProvider timeProvider) : ILibraryMembershipAuditRecorder
{
    public async Task TryRecordInvitationRateLimitedAsync(
        ReadOnlyMemory<byte> anonymousSubjectDigest,
        CancellationToken cancellationToken)
    {
        try
        {
            database.Add(SecurityAuditEvent.InvitationRateLimited(
                anonymousSubjectDigest.ToArray(),
                timeProvider.GetUtcNow()));
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            database.ChangeTracker.Clear();
        }
    }

    public async Task TryRecordInvitationManagementDeniedAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        string operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        try
        {
            database.Add(SecurityAuditEvent.LibraryInvitationManagementDenied(
                actor.AccountId,
                actor.SessionId,
                libraryId,
                operation,
                timeProvider.GetUtcNow()));
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            database.ChangeTracker.Clear();
        }
    }

    public async Task TryRecordMembershipManagementDeniedAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        string operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        try
        {
            database.Add(SecurityAuditEvent.LibraryMembershipManagementDenied(
                actor.AccountId,
                actor.SessionId,
                libraryId,
                operation,
                timeProvider.GetUtcNow()));
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            database.ChangeTracker.Clear();
        }
    }

    public void RecordCreatorOwnerAssigned(
        AuthenticatedRequestActor actor,
        Guid libraryId)
    {
        ArgumentNullException.ThrowIfNull(actor);
        database.Add(SecurityAuditEvent.LibraryCreatorOwnerAssigned(
            actor.AccountId,
            actor.SessionId,
            libraryId,
            timeProvider.GetUtcNow()));
    }

    public void RecordInvitationCreated(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid invitationId,
        string role) =>
        RecordInvitationChanged(
            actor,
            libraryId,
            invitationId,
            role,
            "InvitationCreated");

    public void RecordInvitationRevoked(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid invitationId,
        string role) =>
        RecordInvitationChanged(
            actor,
            libraryId,
            invitationId,
            role,
            "InvitationRevoked");

    public void RecordInvitationAccepted(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid invitationId,
        string role)
    {
        RecordInvitationChanged(
            actor,
            libraryId,
            invitationId,
            role,
            "InvitationAccepted");
        database.Add(SecurityAuditEvent.LibraryMembershipAssigned(
            actor.AccountId,
            actor.SessionId,
            libraryId,
            role,
            timeProvider.GetUtcNow()));
    }

    public void RecordMemberRoleChanged(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid targetAccountId,
        string role) =>
        RecordMembershipChanged(
            actor,
            libraryId,
            targetAccountId,
            role,
            "MemberRoleChanged");

    public void RecordMemberRemoved(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid targetAccountId,
        string role) =>
        RecordMembershipChanged(actor, libraryId, targetAccountId, role, "MemberRemoved");

    private void RecordMembershipChanged(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid targetAccountId,
        string role,
        string reason)
    {
        ArgumentNullException.ThrowIfNull(actor);
        database.Add(SecurityAuditEvent.LibraryMemberManaged(
            actor.AccountId,
            actor.SessionId,
            libraryId,
            targetAccountId,
            role,
            reason,
            timeProvider.GetUtcNow()));
    }

    private void RecordInvitationChanged(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid invitationId,
        string role,
        string reason)
    {
        ArgumentNullException.ThrowIfNull(actor);
        database.Add(SecurityAuditEvent.LibraryInvitationChanged(
            actor.AccountId,
            actor.SessionId,
            libraryId,
            invitationId,
            role,
            reason,
            timeProvider.GetUtcNow()));
    }
}
