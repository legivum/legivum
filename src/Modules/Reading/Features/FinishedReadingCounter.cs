using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Reading.Features;

internal sealed class FinishedReadingCounter(LegivumDbContext database) : IFinishedReadingCounter
{
    public Task<int> CountInYearAsync(
        Guid accountId,
        int year,
        CancellationToken cancellationToken)
    {
        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        return (
            from reading in database.Set<ReadingRecord>().AsNoTracking()
            join attempt in database.Set<ReadingAttempt>().AsNoTracking()
                on reading.Id equals attempt.ReadingId
            where reading.AccountId == accountId &&
                attempt.TrashedAt == null &&
                attempt.Status == ReadingAttemptStatus.Completed &&
                (attempt.FinishedYear == year ||
                 (attempt.FinishedOn >= first && attempt.FinishedOn <= last))
            select attempt.Id)
            .CountAsync(cancellationToken);
    }
}
