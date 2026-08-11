namespace Legivum.Modules.IdentityAccess.Contracts;

public interface ILibraryMembershipAuditRecorder
{
    void RecordCreatorOwnerAssigned(
        AuthenticatedRequestActor actor,
        Guid libraryId);
}
