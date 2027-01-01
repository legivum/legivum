using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Reading.Features;

internal sealed class AssistantReadings(
    LegivumDbContext database,
    ReadingService readings,
    ReadingSessionService sessions,
    WorkRatingService ratings,
    ReadingNoteService notes,
    ICatalogReadingTargetReader targets,
    IAssistantAuditRecorder audit,
    TimeProvider timeProvider) : IAssistantReadings
{
    private const string UnknownTimeZone = "UTC";

    // Longer than anybody reads: a book left open, or a wrong clock.
    private static readonly TimeSpan LongestTimedSession = TimeSpan.FromHours(24);

    public async Task<AssistantReadingOutcome> StartAsync(
        AssistantActor actor,
        AssistantBook book,
        DateOnly? startedOn,
        CancellationToken cancellationToken) =>
        Outcome(await RecordedAsync(actor, AssistantDataChange.ReadingStarted, () => readings.StartAsync(
            actor.AccountId,
            new StartReadingRequest(
                nameof(CatalogReadingTargetKind.LibraryCatalogEntry),
                book.CatalogEntryId,
                book.CopyId,
                startedOn),
            cancellationToken)), AssistantReadingOutcome.AlreadyOpen);

    public async Task<AssistantReadingOutcome> AddPastAsync(
        AssistantActor actor,
        AssistantBook book,
        DateOnly? startedOn,
        DateOnly? finishedOn,
        int? finishedYear,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (await FindWorkAsync(book, cancellationToken) is not Guid workId)
        {
            return AssistantReadingOutcome.NotFound;
        }
        if (await Attempts(actor.AccountId, workId).AnyAsync(
            attempt => attempt.Status == ReadingAttemptStatus.Completed &&
                attempt.FinishedOn == finishedOn &&
                attempt.FinishedYear == finishedYear,
            cancellationToken))
        {
            return AssistantReadingOutcome.Unchanged;
        }
        return Outcome(await RecordedAsync(actor, AssistantDataChange.PastReadingAdded, () => readings.StartAsync(
            actor.AccountId,
            new StartReadingRequest(
                nameof(CatalogReadingTargetKind.LibraryCatalogEntry),
                book.CatalogEntryId,
                book.CopyId,
                startedOn,
                nameof(ReadingAttemptStatus.Completed),
                finishedOn,
                finishedYear),
            cancellationToken)), AssistantReadingOutcome.AlreadyOpen);
    }

    public async Task<AssistantReadingOutcome> ChangeStatusAsync(
        AssistantActor actor,
        AssistantBook book,
        string status,
        DateOnly? finishedOn,
        CancellationToken cancellationToken)
    {
        if (await FindOpenAsync(actor, book, cancellationToken) is not { } open)
        {
            return AssistantReadingOutcome.NotOpen;
        }
        if (open.Status.ToString() == status)
        {
            return AssistantReadingOutcome.Unchanged;
        }
        return Outcome(await RecordedAsync(actor, AssistantDataChange.ReadingStatusChanged, () =>
            readings.ChangeStatusAsync(
                actor.AccountId,
                open.Id,
                new ChangeReadingStatusRequest(open.Revision, status, finishedOn),
                cancellationToken)), AssistantReadingOutcome.NotOpen);
    }

    public async Task<AssistantReadingOutcome> RecordProgressAsync(
        AssistantActor actor,
        AssistantBook book,
        string unit,
        decimal value,
        CancellationToken cancellationToken)
    {
        if (await FindOpenAsync(actor, book, cancellationToken) is not { } open)
        {
            return AssistantReadingOutcome.NotOpen;
        }
        return Outcome(await RecordedAsync(actor, AssistantDataChange.ProgressRecorded, () =>
            readings.AppendProgressAsync(
                actor.AccountId,
                open.Id,
                new AppendReadingProgressRequest(open.Revision, unit, value),
                cancellationToken)), AssistantReadingOutcome.NotOpen);
    }

    public async Task<AssistantReadingOutcome> RateAsync(
        AssistantActor actor,
        AssistantBook book,
        decimal stars,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (await FindWorkAsync(book, cancellationToken) is not Guid workId)
        {
            return AssistantReadingOutcome.NotFound;
        }
        var present = await database.Set<WorkRating>()
            .AsNoTracking()
            .Where(rating => rating.AccountId == actor.AccountId && rating.WorkId == workId)
            .Select(rating => new { rating.Revision, rating.QuarterStars })
            .SingleOrDefaultAsync(cancellationToken);
        if (present?.QuarterStars == stars * 4)
        {
            return AssistantReadingOutcome.Unchanged;
        }
        WorkRatingResult result = await RecordedAsync(actor, AssistantDataChange.BookRated, () => ratings.SetAsync(
            actor.AccountId,
            workId,
            new SetWorkRatingRequest(stars, present?.Revision),
            cancellationToken));
        return result.Status switch
        {
            WorkRatingResultStatus.Saved => AssistantReadingOutcome.Done,
            WorkRatingResultStatus.Invalid => AssistantReadingOutcome.Invalid,
            WorkRatingResultStatus.NotFound => AssistantReadingOutcome.NotFound,
            _ => AssistantReadingOutcome.Outdated,
        };
    }

    public async Task<ReadingSessionResponse?> ReadRunningSessionAsync(
        Guid accountId,
        CancellationToken cancellationToken) =>
        (await sessions.ListAsync(
            accountId,
            readingId: null,
            trashed: false,
            cursorValue: null,
            limit: 1,
            cancellationToken)).List?.Active;

    public async Task<AssistantSessionAnswer> StartSessionAsync(
        AssistantActor actor,
        AssistantBook? book,
        Guid? sessionId,
        DateTimeOffset? startedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        // The same start once more, also when the book was finished since.
        if (sessionId is Guid known &&
            await sessions.ReadByIdAsync(actor.AccountId, known, cancellationToken) is { } repeated)
        {
            return new(AssistantReadingOutcome.AlreadyOpen, repeated);
        }
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (now - startedAt > LongestTimedSession)
        {
            return new(AssistantReadingOutcome.Invalid);
        }
        Guid? readingId = null;
        if (book is not null)
        {
            if (await FindOpenAsync(actor, book, cancellationToken) is not { } open)
            {
                return new(AssistantReadingOutcome.NotOpen);
            }
            readingId = open.ReadingId;
        }
        string timeZoneId = await ReadTimeZoneAsync(actor.AccountId, cancellationToken);
        ReadingSessionResult result = await RecordedAsync(actor, AssistantDataChange.SessionStarted, () =>
            sessions.StartAsync(
                actor.AccountId,
                new StartReadingSessionRequest(
                    readingId,
                    timeZoneId,
                    OffsetAt(timeZoneId, startedAt ?? now),
                    SessionId: sessionId,
                    StartedAt: startedAt),
                cancellationToken));
        return result.Status switch
        {
            ReadingSessionResultStatus.Created => new(AssistantReadingOutcome.Done, result.Session),
            ReadingSessionResultStatus.Existing => new(AssistantReadingOutcome.AlreadyOpen, result.Session),
            ReadingSessionResultStatus.NotFound => new(AssistantReadingOutcome.NotFound),
            ReadingSessionResultStatus.Invalid => new(AssistantReadingOutcome.Invalid),
            _ => new(AssistantReadingOutcome.Outdated),
        };
    }

    public async Task<AssistantSessionAnswer> StopSessionAsync(
        AssistantActor actor,
        Guid? sessionId,
        DateTimeOffset? endedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ReadingSessionResponse? running = await ReadRunningSessionAsync(actor.AccountId, cancellationToken);
        if (running is null || (sessionId is not null && running.Id != sessionId))
        {
            return sessionId is Guid ended &&
                await sessions.ReadByIdAsync(actor.AccountId, ended, cancellationToken) is { } stopped
                    ? new(AssistantReadingOutcome.Unchanged, stopped)
                    : new(AssistantReadingOutcome.NotOpen);
        }
        ReadingSessionResult result = await RecordedAsync(actor, AssistantDataChange.SessionStopped, () =>
            sessions.StopAsync(
                actor.AccountId,
                running.Id,
                new StopReadingSessionRequest(running.Revision, running.Note, endedAt),
                cancellationToken));
        return result.Status switch
        {
            ReadingSessionResultStatus.Updated => new(AssistantReadingOutcome.Done, result.Session),
            ReadingSessionResultStatus.Invalid => new(AssistantReadingOutcome.Invalid),
            _ => new(AssistantReadingOutcome.Outdated),
        };
    }

    public async Task<AssistantSessionAnswer> RecordSessionAsync(
        AssistantActor actor,
        Guid sessionId,
        AssistantBook? book,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (endedAt - startedAt > LongestTimedSession)
        {
            return new(AssistantReadingOutcome.Invalid);
        }
        Guid? readingId = null;
        if (book is not null)
        {
            // The book may have been finished in the app in the meantime.
            readingId = await FindReadingAsync(actor.AccountId, book, cancellationToken);
            if (readingId is null)
            {
                return new(AssistantReadingOutcome.NotOpen);
            }
        }
        string timeZoneId = await ReadTimeZoneAsync(actor.AccountId, cancellationToken);
        ReadingSessionResult result = await RecordedAsync(actor, AssistantDataChange.SessionRecorded, () =>
            sessions.RecordAsync(
                actor.AccountId,
                new RecordReadingSessionRequest(
                    sessionId,
                    readingId,
                    startedAt,
                    endedAt,
                    timeZoneId,
                    OffsetAt(timeZoneId, startedAt)),
                cancellationToken));
        return result.Status switch
        {
            ReadingSessionResultStatus.Created => new(AssistantReadingOutcome.Done, result.Session),
            ReadingSessionResultStatus.Existing => new(AssistantReadingOutcome.Unchanged, result.Session),
            ReadingSessionResultStatus.Invalid => new(AssistantReadingOutcome.Invalid),
            _ => new(AssistantReadingOutcome.Outdated),
        };
    }

    public async Task<AssistantNoteAnswer> AddNoteAsync(
        AssistantActor actor,
        AssistantBook book,
        string? quote,
        string? text,
        int? page,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (await FindWorkAsync(book, cancellationToken) is not Guid workId)
        {
            return new(AssistantReadingOutcome.NotFound);
        }
        // A call repeated after a lost answer must not leave the note twice.
        ReadingNoteResponse? same = (await notes.ListForWorkAsync(actor.AccountId, workId, cancellationToken))
            .Items.FirstOrDefault(note =>
                note.Quote == Canonical(quote) && note.Text == Canonical(text) && note.Page == page);
        if (same is not null)
        {
            return new(AssistantReadingOutcome.Unchanged, same);
        }
        return Answer(await RecordedAsync(actor, AssistantDataChange.NoteAdded, () => notes.SetAsync(
            actor.AccountId,
            Guid.CreateVersion7(),
            new SetReadingNoteRequest(workId, quote, text, page),
            cancellationToken)));
    }

    public async Task<AssistantNoteAnswer> ChangeNoteAsync(
        AssistantActor actor,
        Guid noteId,
        string? quote,
        string? text,
        int? page,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ReadingNoteResponse? before = await database.Set<ReadingNote>()
            .AsNoTracking()
            .Where(note => note.Id == noteId && note.AccountId == actor.AccountId)
            .Select(note => new ReadingNoteResponse(
                note.Id,
                note.WorkId,
                note.Quote,
                note.Text,
                note.Page,
                note.Revision,
                note.CreatedAt,
                note.UpdatedAt))
            .SingleOrDefaultAsync(cancellationToken);
        if (before is null)
        {
            return new(AssistantReadingOutcome.NotFound);
        }
        var wanted = new SetReadingNoteRequest(
            before.WorkId,
            quote is null ? before.Quote : Canonical(quote),
            text is null ? before.Text : Canonical(text),
            page is null ? before.Page : page == 0 ? null : page,
            before.Revision);
        if (wanted.Quote == before.Quote && wanted.Text == before.Text && wanted.Page == before.Page)
        {
            return new(AssistantReadingOutcome.Unchanged, before);
        }
        return Answer(await RecordedAsync(actor, AssistantDataChange.NoteChanged, () => notes.SetAsync(
            actor.AccountId,
            noteId,
            wanted,
            cancellationToken))) with
        { Previous = before };
    }

    // The entry of the log is stored by the same save as the change. Without a
    // change nothing was saved, and forgetting it here keeps it that way.
    private async Task<T> RecordedAsync<T>(AssistantActor actor, AssistantDataChange change, Func<Task<T>> run)
    {
        audit.RecordDataChange(actor, change);
        try
        {
            return await run();
        }
        finally
        {
            database.ChangeTracker.Clear();
        }
    }

    private IQueryable<ReadingAttempt> Attempts(Guid accountId, Guid workId) =>
        from attempt in database.Set<ReadingAttempt>().AsNoTracking()
        join reading in database.Set<ReadingRecord>().AsNoTracking() on attempt.ReadingId equals reading.Id
        where reading.AccountId == accountId && reading.WorkId == workId && attempt.TrashedAt == null
        select attempt;

    private async Task<ReadingAttempt?> FindOpenAsync(
        AssistantActor actor,
        AssistantBook book,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return await FindWorkAsync(book, cancellationToken) is Guid workId
            ? await Attempts(actor.AccountId, workId).SingleOrDefaultAsync(
                attempt => attempt.Status == ReadingAttemptStatus.Reading ||
                    attempt.Status == ReadingAttemptStatus.Paused,
                cancellationToken)
            : null;
    }

    private async Task<Guid?> FindWorkAsync(AssistantBook book, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(book);
        return (await targets.ReadAsync(
            new CatalogReadingTargetQuery(CatalogReadingTargetKind.LibraryCatalogEntry, book.CatalogEntryId),
            cancellationToken))?.WorkId;
    }

    private async Task<Guid?> FindReadingAsync(
        Guid accountId,
        AssistantBook book,
        CancellationToken cancellationToken) =>
        await FindWorkAsync(book, cancellationToken) is Guid workId
            ? await Attempts(accountId, workId)
                .OrderByDescending(attempt => attempt.CreatedAt)
                .Select(attempt => (Guid?)attempt.ReadingId)
                .FirstOrDefaultAsync(cancellationToken)
            : null;

    private async Task<string> ReadTimeZoneAsync(Guid accountId, CancellationToken cancellationToken) =>
        await database.Set<ReadingSession>()
            .AsNoTracking()
            .Where(session => session.AccountId == accountId)
            .OrderByDescending(session => session.CreatedAt)
            .Select(session => session.TimeZoneId)
            .FirstOrDefaultAsync(cancellationToken) ?? UnknownTimeZone;

    private static short OffsetAt(string timeZoneId, DateTimeOffset moment) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo? zone)
            ? (short)zone.GetUtcOffset(moment).TotalMinutes
            : (short)0;

    private static string? Canonical(string? words) => string.IsNullOrWhiteSpace(words) ? null : words.Trim();

    private static AssistantReadingOutcome Outcome(ReadingResult result, AssistantReadingOutcome stateConflict) =>
        result.Status switch
        {
            ReadingResultStatus.Created or ReadingResultStatus.Updated => AssistantReadingOutcome.Done,
            ReadingResultStatus.Invalid => AssistantReadingOutcome.Invalid,
            ReadingResultStatus.NotFound => AssistantReadingOutcome.NotFound,
            ReadingResultStatus.StateConflict => stateConflict,
            _ => AssistantReadingOutcome.Outdated,
        };

    private static AssistantNoteAnswer Answer(ReadingNoteResult result) => result.Status switch
    {
        ReadingNoteResultStatus.Saved => new(AssistantReadingOutcome.Done, result.Note),
        ReadingNoteResultStatus.Invalid => new(AssistantReadingOutcome.Invalid),
        ReadingNoteResultStatus.NotFound => new(AssistantReadingOutcome.NotFound),
        ReadingNoteResultStatus.LimitReached => new(AssistantReadingOutcome.LimitReached),
        _ => new(AssistantReadingOutcome.Outdated),
    };
}
