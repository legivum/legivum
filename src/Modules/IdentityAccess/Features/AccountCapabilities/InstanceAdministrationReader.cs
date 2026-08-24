using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.AccountCapabilities;

internal sealed class InstanceAdministrationReader(LegivumDbContext database)
    : IInstanceAdministrationReader
{
    public async Task<IReadOnlySet<Guid>> ReadActiveAdministratorIdsAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accountIds);
        if (accountIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        Guid[] distinctIds = [.. accountIds.Where(id => id != Guid.Empty).Distinct()];
        Guid[] administratorIds = await database.Set<Account>()
            .AsNoTracking()
            .Where(account =>
                distinctIds.Contains(account.Id) &&
                account.Status == AccountStatus.Active &&
                account.IsInstanceAdmin)
            .Select(account => account.Id)
            .ToArrayAsync(cancellationToken);
        return administratorIds.ToHashSet();
    }

    public async Task<ActiveAccountAdministration?> LockActiveAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "An active transaction and account identifier are required.");
        }

        Account? account = await database.Set<Account>()
            .FromSqlInterpolated(
                $"SELECT * FROM identity.accounts WHERE id = {accountId} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return account?.Status == AccountStatus.Active
            ? new ActiveAccountAdministration(account.IsInstanceAdmin)
            : null;
    }
}
