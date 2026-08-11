using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.SetupState;

internal sealed class SetupStatusService(LegivumDbContext database)
{
    // Setup remains required until the singleton instance-setup row is marked
    // Completed. That transition commits atomically with the first administrator,
    // so the boolean never materialises an account, credential, or token; only
    // the non-sensitive completion condition travels in the SQL query.
    internal async Task<bool> IsSetupRequiredAsync(CancellationToken cancellationToken) =>
        !await database.Set<InstanceSetup>()
            .AnyAsync(
                setup => setup.Id == InstanceSetup.SingletonId &&
                    setup.Status == SetupStatus.Completed,
                cancellationToken);
}
