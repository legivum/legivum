using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Planning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Planning.Features.ToRead;

// Loads an account's list for a change. Changes to one list run one after
// another, so two devices adding books at once both succeed.
internal sealed class ToReadStore(LegivumDbContext database)
{
    internal async Task LockAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A list must be changed in a transaction.");
        }
        string lockKey = $"planning-to-read:{accountId:D}";
        _ = await database.Database.SqlQuery<int>(
                $"SELECT 1 AS \"Value\" FROM pg_advisory_xact_lock(hashtextextended({lockKey}, 0))")
            .SingleAsync(cancellationToken);
    }

    // The books on the list, and the given entry even when it was taken off.
    internal Task<BookList?> LoadAsync(
        Guid accountId,
        Guid? entryId,
        CancellationToken cancellationToken) =>
        database.Set<BookList>()
            .Include(list => list.Entries.Where(entry =>
                entry.TakenOffAt == null || entry.Id == entryId))
            .SingleOrDefaultAsync(
                list => list.AccountId == accountId && list.Kind == BookListKind.ToRead,
                cancellationToken);
}
