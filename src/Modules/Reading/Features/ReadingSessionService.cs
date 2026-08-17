using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Reading.Features;

internal sealed class ReadingSessionService(
    LegivumDbContext database,
    TimeProvider timeProvider)
{
    private const string OneActiveConstraint = "ux_reading_sessions_one_active";

    internal async Task<ReadingSessionResult> StartAsync(
        Guid accountId,
        StartReadingSessionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ReadingId == Guid.Empty)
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

        ReadingSessionResponse? active = await ReadActiveAsync(accountId, cancellationToken);
        if (active is not null)
        {
            return ReadingSessionResult.Existing(active);
        }

        ReadingSession session;
        try
        {
            session = ReadingSession.Start(
                accountId,
                request.ReadingId,
                timeProvider.GetUtcNow(),
                request.TimeZoneId,
                request.UtcOffsetMinutes,
                request.Note);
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

        ReadingSessionResponse created = await ReadByIdAsync(accountId, session.Id, cancellationToken)
            ?? throw new InvalidOperationException("The created reading session could not be read.");
        return ReadingSessionResult.Created(created);
    }

    internal async Task<ReadingSessionResult> ListAsync(
        Guid accountId,
        Guid? readingId,
        int limit,
        CancellationToken cancellationToken)
    {
        if (readingId == Guid.Empty || limit is < 1 or > 50)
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
            .Where(session => session.AccountId == accountId && session.EndedAt != null);
        if (readingId is not null)
        {
            query = query.Where(session => session.ReadingId == readingId);
        }
        List<ReadingSessionRow> rows = await Project(query
            .OrderByDescending(session => session.StartedAt)
            .ThenByDescending(session => session.Id)
            .Take(limit))
            .ToListAsync(cancellationToken);
        IReadOnlyList<ReadingSessionResponse> items = [.. rows.Select(ToResponse)];
        return ReadingSessionResult.Listed(new ReadingSessionListResponse(active, items));
    }

    internal async Task<ReadingSessionResult> StopAsync(
        Guid accountId,
        Guid sessionId,
        StopReadingSessionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ReadingSession? session = await database.Set<ReadingSession>()
            .SingleOrDefaultAsync(
                candidate => candidate.Id == sessionId && candidate.AccountId == accountId,
                cancellationToken);
        if (session is null)
        {
            return ReadingSessionResult.NotFound;
        }
        if (request.ExpectedRevision != session.Revision)
        {
            return ReadingSessionResult.RevisionConflict;
        }

        try
        {
            session.Stop(timeProvider.GetUtcNow(), request.Note);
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

        ReadingSessionResponse updated = await ReadByIdAsync(accountId, session.Id, cancellationToken)
            ?? throw new InvalidOperationException("The stopped reading session could not be read.");
        return ReadingSessionResult.Updated(updated);
    }

    private async Task<ReadingSessionResponse?> ReadActiveAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        ReadingSessionRow? row = await Project(database.Set<ReadingSession>().AsNoTracking().Where(session =>
            session.AccountId == accountId && session.EndedAt == null))
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : ToResponse(row);
    }

    private async Task<ReadingSessionResponse?> ReadByIdAsync(
        Guid accountId,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        ReadingSessionRow? row = await Project(database.Set<ReadingSession>().AsNoTracking().Where(session =>
            session.AccountId == accountId && session.Id == sessionId))
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : ToResponse(row);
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
            session.Revision));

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
            session.Revision);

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
    long Revision);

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
