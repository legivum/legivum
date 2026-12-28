using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Reading.Features;

internal sealed class AccountReadingReader(
    LegivumDbContext database,
    ILibraryReadingBookLocator bookLocator,
    ReadingTitles titles,
    ICatalogReadingTargetReader targetReader,
    ReadingSessionService sessions) : IAccountReadingReader
{
    private const int MaximumPageSize = 50;
    private const int MaximumBookReadings = 20;
    private const int MaximumBookSessions = 20;

    // Stands in a cursor for a reading without a finish date.
    private static readonly DateTimeOffset UnknownDate = DateTimeOffset.MinValue;

    public async Task<IReadOnlyList<AccountReading>> ListCurrentAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        List<Row> rows = await Rows(accountId)
            .Where(row => row.Attempt.Status == ReadingAttemptStatus.Reading ||
                row.Attempt.Status == ReadingAttemptStatus.Paused)
            .OrderByDescending(row => row.Attempt.UpdatedAt)
            .ThenByDescending(row => row.Attempt.Id)
            .Take(MaximumPageSize)
            .ToListAsync(cancellationToken);
        return await DescribeAsync(accountId, rows, cancellationToken);
    }

    public async Task<AccountReadingPage?> ListHistoryAsync(
        Guid accountId,
        AccountReadingHistoryQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ReadingAttemptStatus? status = query.Status switch
        {
            nameof(ReadingAttemptStatus.Completed) => ReadingAttemptStatus.Completed,
            nameof(ReadingAttemptStatus.Abandoned) => ReadingAttemptStatus.Abandoned,
            _ => null,
        };
        ReadingCursor cursor = default;
        if ((query.Status is not null && status is null) ||
            query.Limit is < 1 or > MaximumPageSize ||
            query.FinishedFrom > query.FinishedTo ||
            query.Cursor is not null && !ReadingCursorCodec.TryDecode(query.Cursor, out cursor))
        {
            return null;
        }

        IQueryable<Row> rows = Rows(accountId).Where(row => status == null
            ? row.Attempt.Status == ReadingAttemptStatus.Completed ||
              row.Attempt.Status == ReadingAttemptStatus.Abandoned
            : row.Attempt.Status == status);
        if (query.FinishedFrom is DateOnly from)
        {
            int firstWholeYear = from.DayOfYear == 1 ? from.Year : from.Year + 1;
            rows = rows.Where(row =>
                row.Attempt.FinishedOn >= from ||
                row.Attempt.FinishedYear >= firstWholeYear);
        }
        if (query.FinishedTo is DateOnly to)
        {
            int lastWholeYear = to is { Month: 12, Day: 31 } ? to.Year : to.Year - 1;
            rows = rows.Where(row =>
                row.Attempt.FinishedOn <= to ||
                row.Attempt.FinishedYear <= lastWholeYear);
        }

        // Where a reading stands in the order: its date, the first day of a year
        // that is all the reader knows, or nothing.
        var ordered = rows.Select(row => new
        {
            Row = row,
            At = row.Attempt.FinishedOn ??
                (row.Attempt.FinishedYear == null
                    ? (DateOnly?)null
                    : new DateOnly(row.Attempt.FinishedYear.Value, 1, 1)),
        });
        if (query.Cursor is not null)
        {
            if (cursor.At == UnknownDate)
            {
                ordered = ordered.Where(item =>
                    item.At == null && item.Row.Attempt.Id.CompareTo(cursor.Id) < 0);
            }
            else
            {
                DateOnly date = DateOnly.FromDateTime(cursor.At.UtcDateTime);
                ordered = ordered.Where(item =>
                    item.At == null ||
                    item.At < date ||
                    item.At == date && item.Row.Attempt.Id.CompareTo(cursor.Id) < 0);
            }
        }

        var page = await ordered
            .OrderBy(item => item.At == null)
            .ThenByDescending(item => item.At)
            .ThenByDescending(item => item.Row.Attempt.Id)
            .Take(query.Limit + 1)
            .ToListAsync(cancellationToken);
        string? nextCursor = null;
        if (page.Count > query.Limit)
        {
            page.RemoveAt(query.Limit);
            var last = page[^1];
            nextCursor = ReadingCursorCodec.Encode(new ReadingCursor(
                last.At is DateOnly at
                    ? new DateTimeOffset(at.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
                    : UnknownDate,
                last.Row.Attempt.Id));
        }
        return new AccountReadingPage(
            await DescribeAsync(accountId, [.. page.Select(item => item.Row)], cancellationToken),
            nextCursor);
    }

    public async Task<AccountReadingPage?> ListAllAsync(
        Guid accountId,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > MaximumPageSize ||
            !ReadingCursorCodec.TryDecode(cursor, out ReadingCursor position))
        {
            return null;
        }
        IQueryable<Row> rows = Rows(accountId);
        if (cursor is not null)
        {
            rows = rows.Where(row =>
                row.Attempt.CreatedAt < position.At ||
                row.Attempt.CreatedAt == position.At && row.Attempt.Id.CompareTo(position.Id) < 0);
        }
        List<Row> page = await rows
            .OrderByDescending(row => row.Attempt.CreatedAt)
            .ThenByDescending(row => row.Attempt.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        string? nextCursor = null;
        if (page.Count > limit)
        {
            page.RemoveAt(limit);
            nextCursor = ReadingCursorCodec.Encode(
                new ReadingCursor(page[^1].Attempt.CreatedAt, page[^1].Attempt.Id));
        }
        return new AccountReadingPage(await DescribeAsync(accountId, page, cancellationToken), nextCursor);
    }

    public async Task<AccountBookReadings> ReadBookAsync(
        Guid accountId,
        Guid catalogEntryId,
        CancellationToken cancellationToken)
    {
        CatalogReadingTarget? target = await targetReader.ReadAsync(
            new CatalogReadingTargetQuery(CatalogReadingTargetKind.LibraryCatalogEntry, catalogEntryId),
            cancellationToken);
        if (target is null)
        {
            return new AccountBookReadings([], [], null);
        }

        List<Row> rows = await Rows(accountId)
            .Where(row => row.Reading.WorkId == target.WorkId)
            .OrderByDescending(row => row.Attempt.CreatedAt)
            .ThenByDescending(row => row.Attempt.Id)
            .Take(MaximumBookReadings)
            .ToListAsync(cancellationToken);
        Guid? readingId = await database.Set<ReadingRecord>()
            .AsNoTracking()
            .Where(reading => reading.AccountId == accountId && reading.WorkId == target.WorkId)
            .Select(reading => (Guid?)reading.Id)
            .SingleOrDefaultAsync(cancellationToken);
        ReadingSessionResult? listed = readingId is null
            ? null
            : await sessions.ListAsync(
                accountId,
                readingId,
                trashed: false,
                cursorValue: null,
                MaximumBookSessions,
                cancellationToken);
        return new AccountBookReadings(
            await DescribeAsync(accountId, rows, cancellationToken),
            listed?.List?.Items ?? [],
            (await ReadStarsAsync(accountId, [target.WorkId], cancellationToken))
                .TryGetValue(target.WorkId, out decimal stars) ? stars : null);
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> ReadStarsAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> workIds,
        CancellationToken cancellationToken)
    {
        Guid[] ids = [.. workIds.Distinct()];
        return ids.Length == 0
            ? new Dictionary<Guid, decimal>()
            : await database.Set<WorkRating>()
                .AsNoTracking()
                .Where(rating => rating.AccountId == accountId && ids.Contains(rating.WorkId))
                .ToDictionaryAsync(rating => rating.WorkId, rating => rating.QuarterStars / 4m, cancellationToken);
    }

    public async Task<AccountReadingSummary> SummarizeAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        Dictionary<ReadingAttemptStatus, int> counts = await Rows(accountId)
            .GroupBy(row => row.Attempt.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.Status, item => item.Count, cancellationToken);
        return new AccountReadingSummary(
            counts.GetValueOrDefault(ReadingAttemptStatus.Reading),
            counts.GetValueOrDefault(ReadingAttemptStatus.Paused),
            counts.GetValueOrDefault(ReadingAttemptStatus.Completed),
            counts.GetValueOrDefault(ReadingAttemptStatus.Abandoned));
    }

    // Every query starts here, so none can forget the owner or the trash.
    private IQueryable<Row> Rows(Guid accountId) =>
        from attempt in database.Set<ReadingAttempt>().AsNoTracking()
        join reading in database.Set<ReadingRecord>().AsNoTracking()
            on attempt.ReadingId equals reading.Id
        where reading.AccountId == accountId && attempt.TrashedAt == null
        select new Row { Attempt = attempt, Reading = reading };

    private async Task<IReadOnlyList<AccountReading>> DescribeAsync(
        Guid accountId,
        List<Row> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        IReadOnlyDictionary<Guid, ReadingBookLocation> books = await bookLocator.LocateAsync(
            accountId,
            [.. rows
                .GroupBy(row => row.Reading.WorkId)
                .Select(group => new ReadingBookCandidate(group.Key, group.First().Attempt.CopyId))],
            cancellationToken);
        IReadOnlyDictionary<Guid, CatalogBookProjection> named = await titles.ReadBooksAsync(
            books.Values,
            cancellationToken);

        Guid[] attemptIds = [.. rows.Select(row => row.Attempt.Id)];
        Dictionary<Guid, ReadingProgressResponse> progress = await database.Set<ProgressObservation>()
            .AsNoTracking()
            .Where(observation => attemptIds.Contains(observation.AttemptId))
            .GroupBy(observation => observation.AttemptId)
            .Select(group => group
                .OrderByDescending(observation => observation.RecordedAt)
                .ThenByDescending(observation => observation.Id)
                .Select(observation => new
                {
                    observation.AttemptId,
                    Response = new ReadingProgressResponse(
                        observation.Id,
                        observation.Ordinal,
                        observation.Unit.ToString(),
                        observation.Value,
                        observation.OccurredAt,
                        observation.RecordedAt),
                })
                .First())
            .ToDictionaryAsync(item => item.AttemptId, item => item.Response, cancellationToken);

        IReadOnlyDictionary<Guid, decimal> ratings = await ReadStarsAsync(
            accountId,
            [.. rows.Select(row => row.Reading.WorkId)],
            cancellationToken);
        return [.. rows.Select(row =>
        {
            ReadingBookLocation? book = books.GetValueOrDefault(row.Reading.WorkId);
            CatalogBookProjection? current = book is null
                ? null
                : named.GetValueOrDefault(book.CatalogEntryId);
            return new AccountReading(
                row.Reading.Id,
                current?.PrintedTitle ?? row.Reading.TitleSnapshot,
                current is null ? [] : [.. current.Authors],
                book?.CopyId,
                row.Attempt.Status.ToString(),
                row.Attempt.StartedOn,
                row.Attempt.FinishedOn,
                row.Attempt.FinishedYear,
                progress.GetValueOrDefault(row.Attempt.Id),
                ratings.TryGetValue(row.Reading.WorkId, out decimal stars) ? stars : null);
        })];
    }

    // Member-initialised, so EF Core keeps translating access after the join.
    private sealed class Row
    {
        internal required ReadingAttempt Attempt { get; init; }

        internal required ReadingRecord Reading { get; init; }
    }
}
