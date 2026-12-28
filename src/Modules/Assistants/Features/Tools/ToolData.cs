using System.ComponentModel;

namespace Legivum.Modules.Assistants.Features.Tools;

// The structured results. Field names are what an assistant reads, so they say
// what they mean without the Legivum data model. A value the caller may not see
// is null and its name is listed in notShared, so "not allowed" is never
// mistaken for "not set".

public enum BookReadingStatus
{
    NotStarted,
    Reading,
    Paused,
    Completed,
    Abandoned,
}

public enum FinishedReadingStatus
{
    Completed,
    Abandoned,
}

public enum BookOrder
{
    Newest,
    Title,
}

public sealed record ToReadListData(
    [property: Description("Pass this to move_book_to_read.")]
    long ListRevision,
    int TotalCount,
    [property: Description("In the user's order, the next book to read first.")]
    IReadOnlyList<ToReadEntryData> Entries,
    [property: Description("Pass this as skip to get the next page. Null on the last page.")]
    int? NextSkip,
    IReadOnlyList<string> NotShared);

public sealed record ToReadEntryData(
    Guid EntryId,
    string Title,
    string? Author,
    [property: Description("Use with get_book. Null when no library of the user has the book.")]
    Guid? BookId,
    [property: Description("True for a book somebody typed by name; only then can its title and author be edited.")]
    bool TypedByName,
    [property: Description("Whether the user is reading the book now or has paused it.")]
    bool? ReadingNow,
    string? Note,
    DateTimeOffset AddedAt,
    [property: Description("Pass this when you edit or remove the entry.")]
    long Revision);

public sealed record ToReadChangeData(
    [property: Description("False when the list already was as asked for.")]
    bool Changed,
    long ListRevision,
    ToReadEntryData Entry,
    [property: Description("The entry before an edit, so it can be undone.")]
    ToReadEntryData? Previous,
    IReadOnlyList<string> NotShared);

public sealed record BookSearchData(
    IReadOnlyList<BookData> Books,
    [property: Description("Matching books in all. Present on the first page only.")]
    int? TotalCount,
    [property: Description("Pass this as cursor to get the next page. Null on the last page.")]
    string? NextCursor,
    [property: Description("Fields this access may not read; they are null for that reason.")]
    IReadOnlyList<string> NotShared);

public sealed record BookData(
    Guid BookId,
    string Title,
    string? Subtitle,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    string? Isbn,
    [property: Description("Print, EBook or Audiobook.")]
    string Format,
    Guid LibraryId,
    string LibraryName,
    [property: Description("NotStarted, Reading, Paused, Completed or Abandoned.")]
    string? ReadingStatus,
    [property: Description("Whether the user has finished this book at least once.")]
    bool? HasBeenRead,
    [property: Description("The user's own rating, a quarter star to five, in quarters. Null when not rated.")]
    decimal? Stars,
    [property: Description("Where the copy stands in the house.")]
    string? Location,
    DateTimeOffset AddedAt);

public sealed record BookDetailData(
    Guid BookId,
    string Title,
    string? Subtitle,
    string? OriginalTitle,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    string? Publisher,
    int? PublicationYear,
    string? Language,
    int? PageCount,
    int? DurationSeconds,
    string? Isbn,
    string Format,
    Guid LibraryId,
    bool IsArchived,
    DateTimeOffset AddedAt,
    string? Location,
    [property: Description("The note the user keeps with this copy.")]
    string? Note,
    [property: Description("The user's own rating, a quarter star to five, in quarters. Null when not rated.")]
    decimal? Stars,
    [property: Description("Each time the user read this book, the latest first.")]
    IReadOnlyList<ReadingData>? Readings,
    [property: Description("The latest reading sessions of this book, newest first.")]
    IReadOnlyList<ReadingSessionData>? RecentSessions,
    IReadOnlyList<string> NotShared);

public sealed record ReadingData(
    [property: Description("Use with get_book. Null when the book is no longer in a library.")]
    Guid? BookId,
    string Title,
    IReadOnlyList<string> Authors,
    [property: Description("Reading, Paused, Completed or Abandoned.")]
    string Status,
    [property: Description("Null when the user does not know it.")]
    DateOnly? StartedOn,
    [property: Description("Null for an open reading, and for an ended one when the user does not know the day.")]
    DateOnly? FinishedOn,
    [property: Description("Set when the user knows only the year the reading ended.")]
    int? FinishedYear,
    ReadingProgressData? Progress,
    [property: Description("The user's own rating of the book, a quarter star to five, in quarters. Null when not rated.")]
    decimal? Stars);

public sealed record ReadingProgressData(
    decimal Value,
    [property: Description("Page, Percent, Location or Seconds.")]
    string Unit,
    DateTimeOffset At);

public sealed record ReadingSessionData(
    DateTimeOffset StartedAt,
    long? DurationSeconds,
    string? Note);

public sealed record CurrentReadingData(IReadOnlyList<ReadingData> Readings);

public sealed record ReadingHistoryData(
    IReadOnlyList<ReadingData> Readings,
    [property: Description("Pass this as cursor to get the next page. Null on the last page.")]
    string? NextCursor);

public sealed record LibraryOverviewData(
    IReadOnlyList<LibraryData> Libraries,
    int BookCount,
    ReadingCountsData? Reading,
    IReadOnlyList<string> NotShared);

public sealed record LibraryData(Guid LibraryId, string Name, int BookCount);

public sealed record ReadingCountsData(
    [property: Description("Books in the libraries that the user has not started.")]
    int NotStartedBooks,
    int ReadingNow,
    int Paused,
    [property: Description("Finished readings; a book read twice counts twice.")]
    int FinishedReadings,
    int AbandonedReadings);
