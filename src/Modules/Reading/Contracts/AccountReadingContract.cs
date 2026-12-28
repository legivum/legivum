namespace Legivum.Modules.Reading.Contracts;

// One reading of a book by one account. Readings in the trash are never here.
public sealed record AccountReading(
    Guid ReadingId,
    string Title,
    IReadOnlyList<string> Authors,
    // The copy the account can open for this reading; null when none of its
    // libraries holds the book any more.
    Guid? CopyId,
    string Status,
    DateOnly? StartedOn,
    DateOnly? FinishedOn,
    // Set when the reader knows only the year; FinishedOn is then null.
    int? FinishedYear,
    ReadingProgressResponse? LatestProgress,
    // The account's own rating of the book, a quarter star to five.
    decimal? Stars);

public sealed record AccountReadingPage(
    IReadOnlyList<AccountReading> Items,
    string? NextCursor);

public sealed record AccountBookReadings(
    IReadOnlyList<AccountReading> Readings,
    // The latest sessions of this book, newest first.
    IReadOnlyList<ReadingSessionResponse> Sessions,
    decimal? Stars);

// Readings counted by status. A book read twice counts twice.
public sealed record AccountReadingSummary(
    int Reading,
    int Paused,
    int Completed,
    int Abandoned);

public sealed record AccountReadingHistoryQuery(
    string? Status = null,
    DateOnly? FinishedFrom = null,
    DateOnly? FinishedTo = null,
    int Limit = 20,
    string? Cursor = null);

public interface IAccountReadingReader
{
    // Open readings, the most recently touched first.
    Task<IReadOnlyList<AccountReading>> ListCurrentAsync(
        Guid accountId,
        CancellationToken cancellationToken);

    // Ended readings, the latest finish date first: one with only a year comes
    // after the dated ones of that year, one without either comes last. A date
    // filter keeps a year when all of it is in the range, and no unknown dates.
    // Null when a filter, the limit or the cursor is not valid.
    Task<AccountReadingPage?> ListHistoryAsync(
        Guid accountId,
        AccountReadingHistoryQuery query,
        CancellationToken cancellationToken);

    // Every reading, open or ended, the latest recorded first. Null when the
    // limit or the cursor is not valid.
    Task<AccountReadingPage?> ListAllAsync(
        Guid accountId,
        int limit,
        string? cursor,
        CancellationToken cancellationToken);

    // The caller has already proved that the account may see the catalog entry.
    Task<AccountBookReadings> ReadBookAsync(
        Guid accountId,
        Guid catalogEntryId,
        CancellationToken cancellationToken);

    // The account's own ratings of these works; unrated ones are absent.
    Task<IReadOnlyDictionary<Guid, decimal>> ReadStarsAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> workIds,
        CancellationToken cancellationToken);

    Task<AccountReadingSummary> SummarizeAsync(
        Guid accountId,
        CancellationToken cancellationToken);
}
