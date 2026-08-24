namespace Legivum.Modules.IdentityAccess.Contracts;

public interface ILibraryMembershipAuditRecorder
{
    void RecordCreatorOwnerAssigned(
        AuthenticatedRequestActor actor,
        Guid libraryId);

    void RecordInvitationCreated(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid invitationId,
        string role);

    void RecordInvitationRevoked(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid invitationId,
        string role);

    void RecordInvitationAccepted(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid invitationId,
        string role);

    Task TryRecordInvitationRateLimitedAsync(
        ReadOnlyMemory<byte> anonymousSubjectDigest,
        CancellationToken cancellationToken);

    Task TryRecordInvitationManagementDeniedAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        string operation,
        CancellationToken cancellationToken);
}
