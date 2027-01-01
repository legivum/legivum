namespace Legivum.Modules.Reading.Contracts;

public sealed record StartReadingRequest(
    string TargetKind,
    Guid TargetId,
    Guid? CopyId = null,
    DateOnly? StartedOn = null,
    string? Status = null,
    // For a finished book: the date, only the year, or neither when unknown.
    DateOnly? FinishedOn = null,
    int? FinishedYear = null,
    // Made by a client that started the reading without a connection. Repeating
    // the attempt returns what it began; a work that already has a reading keeps
    // the ID of that one.
    Guid? ReadingId = null,
    Guid? AttemptId = null);

public sealed record ChangeReadingStatusRequest(
    long ExpectedRevision,
    string Status,
    DateOnly? FinishedOn = null);

public sealed record CorrectReadingHistoryRequest(
    long ExpectedRevision,
    string Status,
    DateOnly? StartedOn,
    // The date, only the year, or neither when unknown.
    DateOnly? FinishedOn,
    int? FinishedYear = null);

public sealed record ReadingAttemptRevisionRequest(long ExpectedRevision);

public sealed record AppendReadingProgressRequest(
    long ExpectedRevision,
    string Unit,
    decimal Value,
    DateTimeOffset? OccurredAt = null);

// The times of a reading that was recorded elsewhere first, sent after all of its
// parts. A time in the future counts as now.
public sealed record SetReadingTimesRequest(
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ReadingProgressResponse(
    Guid Id,
    long Ordinal,
    string Unit,
    decimal Value,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt);

public sealed record ReadingAttemptResponse(
    Guid Id,
    Guid? EditionId,
    Guid? CopyId,
    string Status,
    DateOnly? StartedOn,
    DateOnly? FinishedOn,
    DateTimeOffset? TrashedAt,
    long Revision,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    ReadingProgressResponse? LatestProgress,
    IReadOnlyList<ReadingProgressResponse> Progress,
    bool IsProgressTruncated,
    // Set when the reader knows only the year; finishedOn is then null.
    int? FinishedYear = null);

// The copy this account can open for a reading; null when none of its
// libraries holds the work any more.
public sealed record ReadingBookResponse(
    Guid LibraryId,
    Guid CopyId,
    Guid CatalogEntryId,
    // The library's chosen generated cover, when it picked one.
    string? CoverDesign = null);

public sealed record ReadingListItemResponse(
    Guid Id,
    Guid WorkId,
    string Title,
    DateTimeOffset ActivityAt,
    ReadingAttemptResponse? CurrentAttempt,
    ReadingBookResponse? Book = null,
    WorkRatingResponse? Rating = null,
    // When the latest reading ended, for a book that is not being read: the
    // date, only the year, or neither when unknown.
    DateOnly? FinishedOn = null,
    int? FinishedYear = null);

public sealed record ReadingListResponse(
    IReadOnlyList<ReadingListItemResponse> Items,
    string? NextCursor);

// The account's own rating of a work: a quarter star to five stars, in quarters.
public sealed record WorkRatingResponse(
    decimal Stars,
    long Revision,
    DateTimeOffset UpdatedAt);

// Without an expected revision the reader saw no rating yet.
public sealed record SetWorkRatingRequest(
    decimal Stars,
    long? ExpectedRevision = null);

// A work that was rated but never read has no reading.
public sealed record ReadingStateResponse(
    Guid WorkId,
    Guid? ReadingId,
    string? CurrentStatus,
    bool HasCompleted,
    WorkRatingResponse? Rating = null);

public sealed record ReadingStateListResponse(
    IReadOnlyList<ReadingStateResponse> Items);

public sealed record ReadingDetailResponse(
    Guid Id,
    Guid WorkId,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ReadingAttemptResponse> Attempts,
    bool IsHistoryTruncated,
    ReadingBookResponse? Book = null,
    WorkRatingResponse? Rating = null);

public sealed record StartReadingSessionRequest(
    Guid? ReadingId,
    string TimeZoneId,
    short UtcOffsetMinutes,
    string? Note = null,
    // For a timer that was started without a connection: its own ID, so that
    // repeating the request cannot start a second one, and when it began.
    Guid? SessionId = null,
    DateTimeOffset? StartedAt = null);

public sealed record StopReadingSessionRequest(
    long ExpectedRevision,
    string? Note = null,
    // When it was stopped, if the server hears of it only later.
    DateTimeOffset? EndedAt = null);

// A session entered after the reading took place. The client creates the ID, so
// repeating the request returns the first record.
public sealed record RecordReadingSessionRequest(
    Guid SessionId,
    Guid? ReadingId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string TimeZoneId,
    short UtcOffsetMinutes,
    string? Note = null,
    // False when the reader knows only the day and how long they read: the
    // interval then starts with the day and carries nothing but the duration.
    bool TimesKnown = true);

public sealed record CorrectReadingSessionRequest(
    long ExpectedRevision,
    Guid? ReadingId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string TimeZoneId,
    short UtcOffsetMinutes,
    string? Note = null,
    bool TimesKnown = true);

public sealed record ReadingSessionRevisionRequest(long ExpectedRevision);

public sealed record ReadingSessionResponse(
    Guid Id,
    Guid? ReadingId,
    string? ReadingTitle,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    long? DurationSeconds,
    string TimeZoneId,
    short UtcOffsetMinutes,
    string? Note,
    string Source,
    long Revision,
    bool TimesKnown,
    // Set when a session was recorded or corrected: whether it shares time with
    // another one. Overlaps are allowed; the reader is only told.
    bool? OverlapsAnother = null);

public sealed record ReadingSessionListResponse(
    ReadingSessionResponse? Active,
    IReadOnlyList<ReadingSessionResponse> Items,
    string? NextCursor);
