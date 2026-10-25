using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Media.Features.Covers;

internal static class CoverStorageBarrier
{
    // Shared with recovery/backup.sh. Every filesystem publication, unlink,
    // reference mutation, and bounded file read uses this same barrier.
    internal static Task<bool> TryAcquireAsync(LegivumDbContext database, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The cover storage barrier requires a transaction.");
        }
        return database.Database.SqlQueryRaw<bool>(
            "SELECT pg_try_advisory_xact_lock(1280724273, 1) AS \"Value\"").SingleAsync(cancellationToken);
    }
}
