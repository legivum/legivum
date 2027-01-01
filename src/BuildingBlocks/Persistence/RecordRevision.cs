using Microsoft.EntityFrameworkCore;

namespace Legivum.BuildingBlocks.Persistence;

/// <summary>A record as somebody last saw it.</summary>
public sealed record RecordRevision(Guid Id, long Revision);

public static class RecordRevisionExtensions
{
    /// <summary>
    /// Deletes records that are still at the given revision. False when one of
    /// them is not; the caller must then roll back.
    /// </summary>
    public static async Task<bool> DeleteAsync<TRecord>(
        this IReadOnlyCollection<RecordRevision> records,
        Func<long, Guid[], IQueryable<TRecord>> select,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(select);
        foreach (IGrouping<long, RecordRevision> same in records.GroupBy(record => record.Revision))
        {
            Guid[] ids = [.. same.Select(record => record.Id)];
            if (await select(same.Key, ids).ExecuteDeleteAsync(cancellationToken) != ids.Length)
            {
                return false;
            }
        }
        return true;
    }
}
