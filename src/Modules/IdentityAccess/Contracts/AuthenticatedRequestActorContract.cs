namespace Legivum.Modules.IdentityAccess.Contracts;

public sealed record AuthenticatedRequestActor(
    Guid AccountId,
    Guid SessionId,
    bool IsInstanceAdmin);

public interface IAuthenticatedRequestActorAccessor
{
    ValueTask<AuthenticatedRequestActor?> GetCurrentAsync(
        CancellationToken cancellationToken);
}
