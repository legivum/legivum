namespace Legivum.Modules.IdentityAccess.Contracts;

public interface IInstanceAdministrationReader
{
    Task<IReadOnlySet<Guid>> ReadActiveAdministratorIdsAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken);
}
