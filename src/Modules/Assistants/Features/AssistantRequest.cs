using Legivum.Modules.IdentityAccess.Contracts;

namespace Legivum.Modules.Assistants.Features;

// Who is calling, for the length of one HTTP request. The endpoint guard sets
// it once the credential is verified; a tool that runs without it fails.
internal sealed class AssistantRequest
{
    private AssistantActor? actor;

    internal AssistantActor Actor => actor ??
        throw new InvalidOperationException("The assistant request has no verified caller.");

    internal void Authenticate(AssistantActor verified)
    {
        ArgumentNullException.ThrowIfNull(verified);
        if (actor is not null)
        {
            throw new InvalidOperationException("The assistant request already has a caller.");
        }
        actor = verified;
    }
}
