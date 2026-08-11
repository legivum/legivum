using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;

namespace Legivum.Modules.IdentityAccess.Features.Auditing;

internal sealed class LibraryMembershipAuditRecorder(
    LegivumDbContext database,
    TimeProvider timeProvider) : ILibraryMembershipAuditRecorder
{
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
}
