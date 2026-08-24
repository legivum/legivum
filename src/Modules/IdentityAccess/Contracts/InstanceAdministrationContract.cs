namespace Legivum.Modules.IdentityAccess.Contracts;

public interface IInstanceAdministrationReader
{
    Task<IReadOnlySet<Guid>> ReadActiveAdministratorIdsAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken);

    Task<ActiveAccountAdministration?> LockActiveAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken);
}

public sealed record ActiveAccountAdministration(bool IsInstanceAdministrator);
