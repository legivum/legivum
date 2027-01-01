using System.ComponentModel.DataAnnotations;

namespace Legivum.Modules.Assistants.Contracts;

// What a person's own program or device gets with an access key. These answers
// are made for it, not shared with the app: a field the app's answers gain
// later cannot reach a key by accident. None of them has a note, a place, a
// category, a rating or anything about who else uses a library.

public sealed record ProgramBookResponse(
    Guid BookId,
    string Title,
    string? Subtitle,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    string? Isbn,
    string Format,
    Guid LibraryId);

public sealed record ProgramBookListResponse(
    IReadOnlyList<ProgramBookResponse> Items,
    string? NextCursor,
    // Matching books in all; on the first page only.
    int? TotalCount);

public sealed record ProgramBookDetailResponse(
    Guid BookId,
    string Title,
    string? Subtitle,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    string? Isbn,
    string Format,
    Guid LibraryId,
    string? Publisher,
    int? PublicationYear,
    string? Language,
    int? PageCount,
    int? DurationSeconds,
    bool IsArchived);

public sealed record ProgramProgressResponse(
    decimal Value,
    // Page, Percent, Location or Seconds.
    string Unit,
    DateTimeOffset At);

// A book being read now or paused.
public sealed record ProgramReadingResponse(
    // Null when the book is in none of the account's libraries any more.
    Guid? BookId,
    string Title,
    IReadOnlyList<string> Authors,
    string Status,
    DateOnly? StartedOn,
    ProgramProgressResponse? Progress);

public sealed record ProgramReadingListResponse(
    IReadOnlyList<ProgramReadingResponse> Items);

public sealed record ProgramToReadEntryResponse(
    // Null for a book the account does not have.
    Guid? BookId,
    string Title,
    string? Author,
    // Null when the key may not see the readings.
    bool? ReadingNow);

public sealed record ProgramToReadListResponse(
    int TotalCount,
    // In the reader's order, the next book first.
    IReadOnlyList<ProgramToReadEntryResponse> Items,
    // Give this as skip for the next page; null on the last one.
    int? NextSkip);

public sealed record ProgramSessionResponse(
    Guid SessionId,
    // Null for a session without a book.
    Guid? BookId,
    string? BookTitle,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    long? DurationSeconds);

public sealed record ProgramRunningSessionResponse(
    // Null when no timer runs.
    ProgramSessionResponse? Session);

public sealed record ProgramSessionChangeResponse(
    // False when it already was so: the timer ran, or had stopped.
    bool Changed,
    ProgramSessionResponse Session);

public sealed record StartProgramSessionRequest(
    // A book being read now. Without one the session is for no book.
    Guid? BookId = null,
    // The next two are for a timer that began without a connection: a UUID the
    // program makes, and when it began, at most 24 hours ago.
    Guid? SessionId = null,
    DateTimeOffset? StartedAt = null);

public sealed record StopProgramSessionRequest(
    // Stop this session only. Without it, whichever runs.
    Guid? SessionId = null,
    // When the reader stopped, for a request that arrives late.
    DateTimeOffset? EndedAt = null);

public sealed record RecordProgramSessionRequest(
    // A UUID the program makes. Sending it again records nothing new.
    Guid SessionId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    Guid? BookId = null);

// One of the two.
public sealed record RecordProgramProgressRequest(
    [property: Range(1, 10_000_000)] int? Page = null,
    [property: Range(0, 100)] decimal? Percent = null);

public sealed record ProgramProgressChangeResponse(
    // False when the latest progress already said so.
    bool Changed,
    ProgramReadingResponse Reading);
