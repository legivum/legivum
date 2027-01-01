using Legivum.Modules.IdentityAccess.Contracts;

namespace Legivum.Modules.Reading.Contracts;

// A copy the caller has already proved that the account may open.
public sealed record AssistantBook(Guid CopyId, Guid CatalogEntryId);

public enum AssistantReadingOutcome
{
    Done,
    // It already was as asked for; nothing was changed.
    Unchanged,
    NotFound,
    AlreadyOpen,
    NotOpen,
    // A date in the future, a page below one and the like.
    Invalid,
    // Somebody changed it in this very moment.
    Outdated,
    LimitReached,
}

public sealed record AssistantSessionAnswer(
    AssistantReadingOutcome Outcome,
    // The session that was started or stopped, or the one that runs already.
    ReadingSessionResponse? Session = null);

public sealed record AssistantNoteAnswer(
    AssistantReadingOutcome Outcome,
    ReadingNoteResponse? Note = null,
    // The words before a change, so that they can be given back.
    ReadingNoteResponse? Previous = null);

// What an assistant may do with the account's own readings, ratings, timer and
// notes: one thing at a time, by the same rules as the reader. Nothing here
// deletes anything.
public interface IAssistantReadings
{
    Task<AssistantReadingOutcome> StartAsync(
        AssistantActor actor,
        AssistantBook book,
        DateOnly? startedOn,
        CancellationToken cancellationToken);

    // A book finished before it was recorded here. The same finish is not
    // recorded twice.
    Task<AssistantReadingOutcome> AddPastAsync(
        AssistantActor actor,
        AssistantBook book,
        DateOnly? startedOn,
        DateOnly? finishedOn,
        int? finishedYear,
        CancellationToken cancellationToken);

    // The next two change the open reading of the book.
    Task<AssistantReadingOutcome> ChangeStatusAsync(
        AssistantActor actor,
        AssistantBook book,
        string status,
        DateOnly? finishedOn,
        CancellationToken cancellationToken);

    Task<AssistantReadingOutcome> RecordProgressAsync(
        AssistantActor actor,
        AssistantBook book,
        string unit,
        decimal value,
        CancellationToken cancellationToken);

    Task<AssistantReadingOutcome> RateAsync(
        AssistantActor actor,
        AssistantBook book,
        decimal stars,
        CancellationToken cancellationToken);

    // The session that runs now; null when none does.
    Task<ReadingSessionResponse?> ReadRunningSessionAsync(
        Guid accountId,
        CancellationToken cancellationToken);

    // For the open reading of the book, or for none. A device that began without
    // a connection names the session itself and says when it began.
    Task<AssistantSessionAnswer> StartSessionAsync(
        AssistantActor actor,
        AssistantBook? book,
        Guid? sessionId,
        DateTimeOffset? startedAt,
        CancellationToken cancellationToken);

    // Without an ID the one that runs. With one, only that session: a late
    // request cannot stop a session begun since, and a repeated one finds it
    // stopped already. A device that was offline says when it ended.
    Task<AssistantSessionAnswer> StopSessionAsync(
        AssistantActor actor,
        Guid? sessionId,
        DateTimeOffset? endedAt,
        CancellationToken cancellationToken);

    // A session a device timed while it was offline. The device makes the ID, so
    // handing it in twice records it once.
    Task<AssistantSessionAnswer> RecordSessionAsync(
        AssistantActor actor,
        Guid sessionId,
        AssistantBook? book,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken);

    Task<AssistantNoteAnswer> AddNoteAsync(
        AssistantActor actor,
        AssistantBook book,
        string? quote,
        string? text,
        int? page,
        CancellationToken cancellationToken);

    // Null keeps a value; empty text or page 0 clears it.
    Task<AssistantNoteAnswer> ChangeNoteAsync(
        AssistantActor actor,
        Guid noteId,
        string? quote,
        string? text,
        int? page,
        CancellationToken cancellationToken);
}
