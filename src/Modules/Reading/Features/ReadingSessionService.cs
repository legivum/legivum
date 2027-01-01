using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Reading.Features;

internal sealed class ReadingSessionService(
    LegivumDbContext database,
    ReadingTitles titles,
    TimeProvider timeProvider)
{
    private const string OneActiveConstraint = "ux_reading_sessions_one_active";
    private const string PrimaryKeyConstraint = "pk_reading_sessions";

    internal async Task<ReadingSessionResult> StartAsync(
        Guid accountId,
        StartReadingSessionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ReadingId == Guid.Empty || request.SessionId == Guid.Empty)
        {
            return ReadingSessionResult.Invalid;
        }
        if (request.ReadingId is Guid readingId &&
            !await database.Set<ReadingRecord>().AsNoTracking().AnyAsync(
                reading => reading.Id == readingId && reading.AccountId == accountId,
                cancellationToken))
        {
            return ReadingSessionResult.NotFound;
        }

        // The same start once more, perhaps after the session has ended.
        if (request.SessionId is Guid known &&
            await ReadByIdAsync(accountId, known, cancellationToken) is ReadingSessionResponse repeated)
        {
            return ReadingSessionResult.Existing(repeated);
        }
        ReadingSessionResponse? active = await ReadActiveAsync(accountId, cancellationToken);
        if (active is not null)
        {
            return ReadingSessionResult.Existing(active);
        }

        ReadingSession session;
        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            session = ReadingSession.Start(
                accountId,
                request.ReadingId,
                request.StartedAt?.ToUniversalTime() ?? now,
                request.TimeZoneId,
                request.UtcOffsetMinutes,
                request.Note,
                now,
                request.SessionId);
            database.Add(session);
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (ArgumentException)
        {
            database.ChangeTracker.Clear();
            return ReadingSessionResult.Invalid;
        }
        catch (DbUpdateException exception) when (IsOneActiveViolation(exception))
        {
            database.ChangeTracker.Clear();
            ReadingSessionResponse? concurrent = await ReadActiveAsync(accountId, cancellationToken);
            return concurrent is null
                ? ReadingSessionResult.Conflict
                : ReadingSessionResult.Existing(concurrent);
        }
        catch (DbUpdateException exception) when (IsPrimaryKeyViolation(exception))
        {
            database.ChangeTracker.Clear();
            // A concurrent repeat of the same start, unless the ID is not ours.
            ReadingSessionResponse? same = await ReadByIdAsync(
                accountId,
                request.SessionId ?? Guid.Empty,
                cancellationToken);
            return same is null
                ? ReadingSessionResult.Conflict
                : ReadingSessionResult.Existing(same);
        }

        ReadingSessionResponse created = await ReadByIdAsync(accountId, session.Id, cancellationToken)
            ?? throw new InvalidOperationException("The created reading session could not be read.");
        return ReadingSessionResult.Created(created);
    }

    internal async Task<ReadingSessionResult> ListAsync(
        Guid accountId,
        Guid? readingId,
        bool trashed,
        string? cursorValue,
        int limit,
        CancellationToken cancellationToken)
    {
        ReadingCursor cursor = default;
        if (readingId == Guid.Empty || limit is < 1 or > 50 ||
            cursorValue is not null && !ReadingCursorCodec.TryDecode(cursorValue, out cursor))
        {
            return ReadingSessionResult.Invalid;
        }
        if (readingId is Guid requestedReadingId &&
            !await database.Set<ReadingRecord>().AsNoTracking().AnyAsync(
                reading => reading.Id == requestedReadingId && reading.AccountId == accountId,
                cancellationToken))
        {
            return ReadingSessionResult.NotFound;
        }

        ReadingSessionResponse? active = await ReadActiveAsync(accountId, cancellationToken);
        IQueryable<ReadingSession> query = database.Set<ReadingSession>()
            .AsNoTracking()
            .Where(session => session.AccountId == accountId &&
                session.EndedAt != null && session.TrashedAt != null == trashed);
        if (readingId is not null)
        {
            query = query.Where(session => session.ReadingId == readingId);
        }
        if (cursorValue is not null)
        {
            query = query.Where(session =>
                session.StartedAt < cursor.At ||
                session.StartedAt == cursor.At &&
                session.Id.CompareTo(cursor.Id) < 0);
        }
        List<ReadingSessionRow> rows = await Project(query
            .OrderByDescending(session => session.StartedAt)
            .ThenByDescending(session => session.Id)
            .Take(limit + 1))
            .ToListAsync(cancellationToken);
        string? nextCursor = null;
        if (rows.Count > limit)
        {
            rows.RemoveAt(limit);
            nextCursor = ReadingCursorCodec.Encode(new ReadingCursor(rows[^1].StartedAt, rows[^1].Id));
        }
        IReadOnlyList<ReadingSessionResponse> items = await DescribeAsync(
            accountId,
            rows,
            cancellationToken);
        return ReadingSessionResult.Listed(
            new ReadingSessionListResponse(active, items, nextCursor));
    }

    internal Task<ReadingSessionResult> StopAsync(
        Guid accountId,
        Guid sessionId,
        StopReadingSessionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ChangeAsync(
            accountId,
            sessionId,
            request.ExpectedRevision,
            session =>
            {
                DateTimeOffset now = timeProvider.GetUtcNow();
                session.Stop(request.EndedAt?.ToUniversalTime() ?? now, request.Note, now);
            },
            cancellationToken);
    }

    internal async Task<ReadingSessionResult> RecordAsync(
        Guid accountId,
        RecordReadingSessionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ReadingId is Guid readingId &&
            !await OwnsReadingAsync(accountId, readingId, cancellationToken))
        {
            return ReadingSessionResult.NotFound;
        }
        ReadingSessionResponse? existing = await ReadByIdAsync(
            accountId,
            request.SessionId,
            cancellationToken);
        if (existing is not null)
        {
            return ReadingSessionResult.Existing(existing);
        }

        ReadingSession session;
        try
        {
            session = ReadingSession.Record(
                request.SessionId,
                accountId,
                request.ReadingId,
                request.StartedAt.ToUniversalTime(),
                request.EndedAt.ToUniversalTime(),
                request.TimeZoneId,
                request.UtcOffsetMinutes,
                request.Note,
                request.TimesKnown,
                timeProvider.GetUtcNow());
            database.Add(session);
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (ArgumentException)
        {
            database.ChangeTracker.Clear();
            return ReadingSessionResult.Invalid;
        }
        catch (DbUpdateException exception) when (IsPrimaryKeyViolation(exception))
        {
            database.ChangeTracker.Clear();
            // A concurrent repeat of the same request, unless the ID is not ours.
            existing = await ReadByIdAsync(accountId, request.SessionId, cancellationToken);
            return existing is null
                ? ReadingSessionResult.Conflict
                : ReadingSessionResult.Existing(existing);
        }
        return ReadingSessionResult.Created(
            await ReadChangedAsync(accountId, session, cancellationToken));
    }

    internal async Task<ReadingSessionResult> CorrectAsync(
        Guid accountId,
        Guid sessionId,
        CorrectReadingSessionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ReadingId is Guid readingId &&
            !await OwnsReadingAsync(accountId, readingId, cancellationToken))
        {
            return ReadingSessionResult.NotFound;
        }
        return await ChangeAsync(
            accountId,
            sessionId,
            request.ExpectedRevision,
            session => session.Correct(
                request.ReadingId,
                request.StartedAt.ToUniversalTime(),
                request.EndedAt.ToUniversalTime(),
                request.TimeZoneId,
                request.UtcOffsetMinutes,
                request.Note,
                request.TimesKnown,
                timeProvider.GetUtcNow()),
            cancellationToken);
    }

    internal Task<ReadingSessionResult> MoveToTrashAsync(
        Guid accountId,
        Guid sessionId,
        ReadingSessionRevisionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ChangeAsync(
            accountId,
            sessionId,
            request.ExpectedRevision,
            session => session.MoveToTrash(timeProvider.GetUtcNow()),
            cancellationToken);
    }

    internal Task<ReadingSessionResult> RestoreAsync(
        Guid accountId,
        Guid sessionId,
        ReadingSessionRevisionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ChangeAsync(
            accountId,
            sessionId,
            request.ExpectedRevision,
            session => session.Restore(timeProvider.GetUtcNow()),
            cancellationToken);
    }

    private async Task<ReadingSessionResult> ChangeAsync(
        Guid accountId,
        Guid sessionId,
        long expectedRevision,
        Action<ReadingSession> change,
        CancellationToken cancellationToken)
    {
        ReadingSession? session = await database.Set<ReadingSession>()
            .SingleOrDefaultAsync(
                candidate => candidate.Id == sessionId && candidate.AccountId == accountId,
                cancellationToken);
        if (session is null)
        {
            return ReadingSessionResult.NotFound;
        }
        if (expectedRevision != session.Revision)
        {
            return ReadingSessionResult.RevisionConflict;
        }

        try
        {
            change(session);
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (ArgumentException)
        {
            database.ChangeTracker.Clear();
            return ReadingSessionResult.Invalid;
        }
        catch (InvalidOperationException)
        {
            database.ChangeTracker.Clear();
            return ReadingSessionResult.Conflict;
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return ReadingSessionResult.RevisionConflict;
        }
        return ReadingSessionResult.Updated(
            await ReadChangedAsync(accountId, session, cancellationToken));
    }

    private Task<bool> OwnsReadingAsync(
        Guid accountId,
        Guid readingId,
        CancellationToken cancellationToken) =>
        database.Set<ReadingRecord>().AsNoTracking().AnyAsync(
            reading => reading.Id == readingId && reading.AccountId == accountId,
            cancellationToken);

    private async Task<ReadingSessionResponse> ReadChangedAsync(
        Guid accountId,
        ReadingSession session,
        CancellationToken cancellationToken)
    {
        // A running timer ends in the future as far as overlaps are concerned.
        // Without clock times there is nothing to compare.
        bool overlaps = session.TimesKnown && session.StartedAt < session.EndedAt &&
            await database.Set<ReadingSession>().AsNoTracking().AnyAsync(
                other => other.AccountId == accountId &&
                    other.Id != session.Id &&
                    other.TrashedAt == null &&
                    other.TimesKnown &&
                    other.StartedAt < session.EndedAt &&
                    (other.EndedAt == null || other.EndedAt > session.StartedAt),
                cancellationToken);
        ReadingSessionResponse changed = await ReadByIdAsync(accountId, session.Id, cancellationToken)
            ?? throw new InvalidOperationException("The changed reading session could not be read.");
        return changed with { OverlapsAnother = overlaps };
    }

    private async Task<ReadingSessionResponse?> ReadActiveAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        ReadingSessionRow? row = await Project(database.Set<ReadingSession>().AsNoTracking().Where(session =>
            session.AccountId == accountId && session.EndedAt == null))
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : (await DescribeAsync(accountId, [row], cancellationToken))[0];
    }

    internal async Task<ReadingSessionResponse?> ReadByIdAsync(
        Guid accountId,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        ReadingSessionRow? row = await Project(database.Set<ReadingSession>().AsNoTracking().Where(session =>
            session.AccountId == accountId && session.Id == sessionId))
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : (await DescribeAsync(accountId, [row], cancellationToken))[0];
    }

    private IQueryable<ReadingSessionRow> Project(IQueryable<ReadingSession> query) =>
        query.Select(session => new ReadingSessionRow(
            session.Id,
            session.ReadingId,
            session.ReadingId == null
                ? null
                : database.Set<ReadingRecord>()
                    .Where(reading => reading.Id == session.ReadingId)
                    .Select(reading => reading.TitleSnapshot)
                    .Single(),
            session.StartedAt,
            session.EndedAt,
            session.TimeZoneId,
            session.UtcOffsetMinutes,
            session.Note,
            session.Source.ToString(),
            session.Revision,
            session.TimesKnown));

    private async Task<IReadOnlyList<ReadingSessionResponse>> DescribeAsync(
        Guid accountId,
        List<ReadingSessionRow> rows,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<Guid, string> named = await titles.ReadForReadingsAsync(
            accountId,
            rows.Where(row => row.ReadingId is not null).Select(row => row.ReadingId!.Value),
            cancellationToken);
        return [.. rows.Select(row => ToResponse(
            row.ReadingId is Guid readingId && named.TryGetValue(readingId, out string? title)
                ? row with { ReadingTitle = title }
                : row))];
    }

    private static ReadingSessionResponse ToResponse(ReadingSessionRow session) =>
        new(
            session.Id,
            session.ReadingId,
            session.ReadingTitle,
            session.StartedAt,
            session.EndedAt,
            session.EndedAt is null
                ? null
                : (long)(session.EndedAt.Value - session.StartedAt).TotalSeconds,
            session.TimeZoneId,
            session.UtcOffsetMinutes,
            session.Note,
            session.Source,
            session.Revision,
            session.TimesKnown);

    private static bool IsPrimaryKeyViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: PrimaryKeyConstraint,
        };

    private static bool IsOneActiveViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: OneActiveConstraint,
        };
}

internal sealed record ReadingSessionRow(
    Guid Id,
    Guid? ReadingId,
    string? ReadingTitle,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    string TimeZoneId,
    short UtcOffsetMinutes,
    string? Note,
    string Source,
    long Revision,
    bool TimesKnown);

internal sealed record ReadingSessionResult(
    ReadingSessionResultStatus Status,
    ReadingSessionResponse? Session = null,
    ReadingSessionListResponse? List = null)
{
    internal static ReadingSessionResult Invalid { get; } = new(ReadingSessionResultStatus.Invalid);
    internal static ReadingSessionResult NotFound { get; } = new(ReadingSessionResultStatus.NotFound);
    internal static ReadingSessionResult Conflict { get; } = new(ReadingSessionResultStatus.Conflict);
    internal static ReadingSessionResult RevisionConflict { get; } = new(ReadingSessionResultStatus.RevisionConflict);
    internal static ReadingSessionResult Created(ReadingSessionResponse session) =>
        new(ReadingSessionResultStatus.Created, session);
    internal static ReadingSessionResult Existing(ReadingSessionResponse session) =>
        new(ReadingSessionResultStatus.Existing, session);
    internal static ReadingSessionResult Updated(ReadingSessionResponse session) =>
        new(ReadingSessionResultStatus.Updated, session);
    internal static ReadingSessionResult Listed(ReadingSessionListResponse list) =>
        new(ReadingSessionResultStatus.Listed, List: list);
}

internal enum ReadingSessionResultStatus
{
    Invalid,
    NotFound,
    Conflict,
    RevisionConflict,
    Created,
    Existing,
    Updated,
    Listed,
}
