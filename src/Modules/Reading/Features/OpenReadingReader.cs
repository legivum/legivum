using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Reading.Features;

internal sealed class OpenReadingReader(LegivumDbContext database) : IOpenReadingReader
{
    public async Task<IReadOnlyDictionary<Guid, OpenReading>> ReadAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> workIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workIds);
        if (workIds.Count == 0)
        {
            return new Dictionary<Guid, OpenReading>();
        }
        var rows = await (
            from reading in database.Set<ReadingRecord>().AsNoTracking()
            join attempt in database.Set<ReadingAttempt>().AsNoTracking()
                on reading.Id equals attempt.ReadingId
            where reading.AccountId == accountId &&
                workIds.Contains(reading.WorkId) &&
                attempt.TrashedAt == null &&
                (attempt.Status == ReadingAttemptStatus.Reading ||
                 attempt.Status == ReadingAttemptStatus.Paused)
            select new { reading.WorkId, reading.Id, attempt.Status })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(
            row => row.WorkId,
            row => new OpenReading(row.Id, row.Status.ToString()));
    }
}
