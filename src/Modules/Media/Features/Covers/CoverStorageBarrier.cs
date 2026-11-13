using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Media.Features.Covers;

internal static class CoverStorageBarrier
{
    // Shared with recovery/backup.sh. Every filesystem publication, unlink,
    // reference mutation, and bounded file read uses this same barrier.
    internal static Task<bool> TryAcquireAsync(LegivumDbContext database, CancellationToken cancellationToken)
        => AcquireAsync(database, "SELECT pg_try_advisory_xact_lock(1280724273, 1) AS \"Value\"", cancellationToken);

    internal static Task<bool> TryAcquireReadAsync(LegivumDbContext database, CancellationToken cancellationToken)
        => AcquireAsync(database, "SELECT pg_try_advisory_xact_lock_shared(1280724273, 1) AS \"Value\"", cancellationToken);

    private static Task<bool> AcquireAsync(LegivumDbContext database, string sql, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The cover storage barrier requires a transaction.");
        }
        return database.Database.SqlQueryRaw<bool>(sql).SingleAsync(cancellationToken);
    }
}
