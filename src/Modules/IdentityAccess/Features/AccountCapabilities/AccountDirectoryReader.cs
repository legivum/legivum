using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.AccountCapabilities;

internal sealed class AccountDirectoryReader(LegivumDbContext database)
    : IAccountDirectoryReader
{
    public async Task<IReadOnlyDictionary<Guid, string>> ReadUsernamesAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accountIds);
        Guid[] distinctIds = [.. accountIds.Where(id => id != Guid.Empty).Distinct()];
        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, string>();
        }

        return await database.Set<Account>()
            .AsNoTracking()
            .Where(account => distinctIds.Contains(account.Id))
            .Select(account => new { account.Id, account.Username })
            .ToDictionaryAsync(
                account => account.Id,
                account => account.Username,
                cancellationToken);
    }
}
