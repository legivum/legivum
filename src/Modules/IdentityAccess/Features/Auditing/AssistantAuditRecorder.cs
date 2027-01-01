using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;

namespace Legivum.Modules.IdentityAccess.Features.Auditing;

internal sealed class AssistantAuditRecorder(
    LegivumDbContext database,
    TimeProvider timeProvider) : IAssistantAuditRecorder
{
    public void RecordReadingListChange(AssistantActor actor, AssistantListChange change)
    {
        ArgumentNullException.ThrowIfNull(actor);
        database.Add(SecurityAuditEvent.AssistantChangedReadingList(
            actor.AccountId,
            actor.CredentialKind,
            actor.CredentialId,
            actor.Permissions,
            change,
            timeProvider.GetUtcNow()));
    }

    public void RecordDataChange(AssistantActor actor, AssistantDataChange change)
    {
        ArgumentNullException.ThrowIfNull(actor);
        database.Add(SecurityAuditEvent.AssistantChangedData(
            actor.AccountId,
            actor.CredentialKind,
            actor.CredentialId,
            actor.Permissions,
            change,
            timeProvider.GetUtcNow()));
    }

    public void RecordCategoryChange(AssistantActor actor, AssistantCategoryChange change)
    {
        ArgumentNullException.ThrowIfNull(actor);
        database.Add(SecurityAuditEvent.AssistantChangedCategories(
            actor.AccountId,
            actor.CredentialKind,
            actor.CredentialId,
            actor.Permissions,
            change,
            timeProvider.GetUtcNow()));
    }
}
