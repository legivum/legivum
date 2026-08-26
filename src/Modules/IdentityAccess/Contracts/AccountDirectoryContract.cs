namespace Legivum.Modules.IdentityAccess.Contracts;

public interface IAccountDirectoryReader
{
    Task<IReadOnlyDictionary<Guid, string>> ReadUsernamesAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken);
}
