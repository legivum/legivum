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
    [property: Description("The publisher's series the book belongs to. Null when it is in none.")]
    BookSeriesData? Series,
    [property: Description("The categories the members of the library sorted the book into. Empty when it is in none.")]
    IReadOnlyList<string>? Categories,
    DateTimeOffset AddedAt);

public sealed record BookSeriesData(
    string Title,
    [property: Description("Its number there as printed, such as 12 or 3a.")]
    string? Number);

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
    [property: Description("The publisher's series the book belongs to. Null when it is in none.")]
    BookSeriesData? Series,
    [property: Description("The categories the members of the library sorted the book into. Empty when it is in none.")]
    IReadOnlyList<string>? Categories,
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

public sealed record CurrentReadingData(
    IReadOnlyList<ReadingData> Readings,
    [property: Description("The reading session whose timer runs now. Null when none does.")]
    RunningSessionData? RunningSession);

public sealed record RunningSessionData(
    [property: Description("Null when the session is for no book.")]
    string? BookTitle,
    DateTimeOffset StartedAt);

public sealed record ReadingChangeData(
    bool Changed,
    [property: Description("The latest reading of the book as it is now. Null when it was only rated.")]
    ReadingData? Reading,
    [property: Description("The user's own rating now. Null when not rated.")]
    decimal? Stars,
    [property: Description("The rating before, when this call changed it.")]
    decimal? PreviousStars);

public sealed record SessionChangeData(
    string? BookTitle,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    long? DurationSeconds);

public sealed record GoalChangeData(
    bool Changed,
    int Year,
    int? TargetBooks,
    [property: Description("The goal before. Null when there was none.")]
    int? PreviousTargetBooks,
    int FinishedBooks);

public sealed record NoteChangeData(
    bool Changed,
    NoteWordsData Note,
    [property: Description("The note before this change, so that it can be given back.")]
    NoteWordsData? Previous);

public sealed record NoteWordsData(Guid NoteId, string? Quote, string? Text, int? Page);

public sealed record BookChangeData(
    bool Changed,
    Guid BookId,
    [property: Description("Only the details that changed.")]
    IReadOnlyList<ChangedDetailData> Details);

public sealed record ChangedDetailData(
    string Detail,
    string? Before,
    string? After);

public sealed record PlaceData(
    Guid PlaceId,
    string Name,
    [property: Description("The place it is in, such as the room of a shelf. Null at the top.")]
    Guid? ParentPlaceId);

public sealed record ReadingHistoryData(
    IReadOnlyList<ReadingData> Readings,
    [property: Description("Pass this as cursor to get the next page. Null on the last page.")]
    string? NextCursor);

public sealed record LibraryOverviewData(
    IReadOnlyList<LibraryData> Libraries,
    int BookCount,
    [property: Description("Books in no category, in all libraries. search_books with withoutCategory lists them.")]
    int? BooksWithoutCategory,
    ReadingCountsData? Reading,
    IReadOnlyList<string> NotShared);

public sealed record LibraryData(
    Guid LibraryId,
    string Name,
    int BookCount,
    [property: Description("Whether the user may edit the books of this library, and so their categories.")]
    bool? MayEditBooks,
    [property: Description("The library's categories by name. All its members see and share them.")]
    IReadOnlyList<CategoryData>? Categories,
    [property: Description("The places of the library, for move_book. Null when this access may not change places.")]
    IReadOnlyList<PlaceData>? Places);

public sealed record CategoryData(
    string Name,
    [property: Description("Books in exactly this category.")]
    int BookCount,
    [property: Description("The category it lies under. Null at the top.")]
    string? Parent,
    [property: Description("Books in it and in all categories below it, each counted once.")]
    int TotalBookCount);

public sealed record ReadingGoalData(
    int Year,
    [property: Description("How many books the user wants to finish in the year. Null when no goal is set.")]
    int? TargetBooks,
    [property: Description("Readings finished in the year so far; a book read twice counts twice.")]
    int FinishedBooks,
    [property: Description("Books still to finish, 0 when the goal is reached. Null when no goal is set.")]
    int? RemainingBooks);

public sealed record ReadingNoteListData(
    [property: Description("Newest first.")]
    IReadOnlyList<ReadingNoteData> Notes,
    [property: Description("Pass this as cursor to get the next page. Null on the last page.")]
    string? NextCursor);

public sealed record ReadingNoteData(
    [property: Description("Use with change_reading_note.")]
    Guid NoteId,
    string BookTitle,
    [property: Description("Use with get_book. Null when the book is no longer in a library.")]
    Guid? BookId,
    [property: Description("Words copied from the book.")]
    string? Quote,
    [property: Description("What the user wrote about it.")]
    string? Text,
    int? Page,
    DateTimeOffset CreatedAt);

public sealed record BookCategoriesInput(
    [property: Description("bookId from search_books.")]
    Guid BookId,
    [property: Description("All categories the book is to have afterwards, at most 10. Name the ones it keeps too; an empty list takes all away.")]
    IReadOnlyList<string> Categories);

public sealed record CategoryPlaceInput(
    [property: Description("Name of the category. One the library does not have is made, also without books.")]
    string Category,
    [property: Description("Name of the category it is to lie under, made too if it is missing. Null puts it at the top.")]
    string? Parent);

public sealed record CategoryPlanData(
    [property: Description("Pass this to commit_category_changes, only after the user agreed. It works once.")]
    string ConfirmationToken,
    DateTimeOffset ExpiresAt,
    Guid LibraryId,
    string LibraryName,
    int ChangedBookCount,
    [property: Description("Books that already are as asked for. They are not listed.")]
    int UnchangedBookCount,
    [property: Description("Names the library does not have yet. The plan makes them.")]
    IReadOnlyList<string> NewCategories,
    IReadOnlyList<PlannedCategoryData> Categories,
    IReadOnlyList<PlannedBookData> Books,
    [property: Description("The categories that are new or move. Show these to the user as well.")]
    IReadOnlyList<PlannedPlaceData> Places);

public sealed record PlannedPlaceData(
    string Category,
    bool IsNew,
    [property: Description("The category it lies under now. Null at the top and for a new one.")]
    string? ParentBefore,
    [property: Description("The category it lies under afterwards. Null at the top.")]
    string? ParentAfter);

public sealed record PlannedCategoryData(
    string Name,
    [property: Description("Books that get this category.")]
    int GivenTo,
    [property: Description("Books that lose it.")]
    int TakenFrom);

public sealed record PlannedBookData(
    Guid BookId,
    string Title,
    IReadOnlyList<string> Before,
    IReadOnlyList<string> After);

public sealed record CategoryCommitData(
    [property: Description("Pass this to undo_category_changes to go back.")]
    Guid PlanId,
    int ChangedBookCount,
    [property: Description("Categories that were made or moved.")]
    int ChangedCategoryCount,
    [property: Description("Until when it can be undone.")]
    DateTimeOffset UndoUntil);

public sealed record CategoryUndoData(
    [property: Description("Books that have their earlier categories again.")]
    int RestoredBookCount,
    [property: Description("Books that were changed in the meantime and stay as they are.")]
    int LeftAloneBookCount,
    [property: Description("Categories the plan had made that are gone again.")]
    int RemovedCategoryCount,
    [property: Description("Categories that lie where they did before.")]
    int MovedBackCategoryCount,
    [property: Description("Categories the plan made or moved that are used or changed since and stay as they are.")]
    int LeftAloneCategoryCount);

public sealed record ReadingCountsData(
    [property: Description("Books in the libraries that the user has not started.")]
    int NotStartedBooks,
    int ReadingNow,
    int Paused,
    [property: Description("Finished readings; a book read twice counts twice.")]
    int FinishedReadings,
    int AbandonedReadings);
